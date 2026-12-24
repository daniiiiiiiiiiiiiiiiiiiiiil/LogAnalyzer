import csv
import json
import sqlite3
import subprocess
import tempfile
import unittest
from collections import Counter
from pathlib import Path
from contextlib import closing
from test_cli import ROOT, DLL


class Dashboard(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        self.db = self.folder / 'workspace.db'
        sample = ROOT / 'samples/analytics.json'
        self.events = json.loads(sample.read_text(encoding='utf8'))['Events']
        self.run_cli('import', 'Тест', sample)

    def run_cli(self, *args, fail=False):
        result = subprocess.run(['dotnet', DLL, 'work', self.db, *args], cwd=self.folder,
                                capture_output=True, encoding='utf8', timeout=30)
        self.assertEqual(result.returncode, int(fail), result.stderr)
        if fail:
            self.assertTrue(result.stderr)
        else:
            return json.loads(result.stdout)

    def csv(self, name):
        path = self.folder / name
        self.assertTrue(path.read_bytes().startswith(b'\xef\xbb\xbf'))
        with path.open(encoding='utf-8-sig', newline='') as stream:
            return list(csv.reader(stream, delimiter=';'))

    def test_search_sort_reset(self):
        found = self.run_cli('search', '1', 'text=сБоЙ', 'pc=pc-1', 'provider=display',
                             'code=4101', 'sort=time', 'order=desc')
        self.assertEqual([x['RecordNo'] for x in found['Rows']], [19, 1])
        self.assertEqual(len(self.run_cli('search', '1', 'text=PC-1')['Rows']), 12)
        self.assertFalse(self.run_cli('search', '1', 'text=нет такого')['Rows'])
        self.assertEqual(len(self.run_cli('search', '1')['Rows']), 36)
        self.run_cli('search', '1', 'code=65536', fail=True)
        self.run_cli('stats', '1', 'from=2026-03-01T10:12:00Z', fail=True)

    def test_metrics_and_changes(self):
        summary = self.run_cli('stats', '1')
        self.assertEqual(summary['Metrics'], {'Всего':36, 'Критические':6, 'Ошибки':12,
            'Предупреждения':6, 'Информация':12, 'Компьютеры':3, 'Поставщики':6})
        self.assertEqual(list(summary['Categories'].values()), [6]*6)
        counts = Counter(e['Time'][14:16] for e in self.events if e['Level'] in (1, 2))
        self.assertEqual(list(summary['Errors'].values()), [counts[f'{i:02}'] for i in range(12)])
        args = ['from=2026-03-01T10:00:00Z', 'to=2026-03-01T10:02:00Z', 'provider=Display']
        selected = self.run_cli('stats', '1', *args)
        self.assertEqual(selected['Categories'], {'Драйверы': 1})
        self.assertEqual(list(selected['Errors'].values()), [1, 0])
        self.run_cli('delete', '1', '1')
        empty = self.run_cli('stats', '1', *args)
        self.assertFalse(empty['Categories'])
        self.assertFalse(empty['Errors'])
        self.assertEqual(sum(empty['Metrics'].values()), 0)

    def test_csv_modes(self):
        self.run_cli('export', '1', 'all', 'all.csv', 'level=1')
        self.assertEqual(len(self.csv('all.csv')), 37)
        filters = ['text=Сбой', 'code=4101', 'level=2', 'order=desc']
        self.run_cli('export', '1', 'view', 'view.csv', *filters)
        rows = self.csv('view.csv')
        self.assertEqual(rows[0][7], 'Категория')
        self.assertEqual([r[0] for r in rows[1:]], ['25', '1'])
        self.assertEqual(rows[1][8], 'Сбой видеодрайвера')
        self.run_cli('export', '1', 'stats', 'stats.csv', *filters)
        stats = self.csv('stats.csv')
        self.assertIn(['Сводка', 'Всего', '2'], stats)
        self.assertIn(['Категория', 'Драйверы', '2'], stats)
        self.run_cli('export', '1', 'all', 'view.csv', fail=True)
        self.assertEqual(self.csv('view.csv'), rows)
        self.assertEqual(self.run_cli('history', 'Ошибка', 'Экспорт')[0]['Result'], 'Ошибка')

    def test_history_and_escaping(self):
        changed = dict(self.events[0], Message='=10;"пример"\nпродолжение')
        (self.folder / 'change.json').write_text(json.dumps(changed))
        self.run_cli('edit', '1', 'change.json')
        self.run_cli('export', '1', 'all', 'all.csv')
        self.assertEqual(self.csv('all.csv')[1][8], "'" + changed['Message'])
        self.run_cli('remove', '1')
        history = self.run_cli('history', '1/1', 'изменение')
        self.assertEqual(len(history), 1)
        self.assertEqual(json.loads(history[0]['Before'])['Message'], self.events[0]['Message'])
        self.assertEqual(json.loads(history[0]['After'])['Message'], changed['Message'])
        self.assertEqual(len(self.run_cli('history', '', 'Удаление')), 37)
        with closing(sqlite3.connect(self.db)) as db:
            self.assertEqual(db.execute('pragma foreign_key_check').fetchall(), [])

    def test_existing_database_upgrade_and_rejected_change(self):
        # Remove only the new audit objects to reproduce the previous schema.
        with closing(sqlite3.connect(self.db)) as db:
            for table in ('draft', 'entry'):
                for op in ('insert', 'update', 'delete'):
                    db.execute(f'DROP TRIGGER log_{table}_{op}')
            db.execute('DROP TABLE audit')
        self.assertEqual(self.run_cli('stats', '1')['Metrics']['Всего'], 36)
        self.assertEqual(self.run_cli('history'), [])
        self.run_cli('rename', '1', ' ', fail=True)
        self.run_cli('rename', '1', 'Новый')
        changes = self.run_cli('history', '', 'Изменение')
        self.assertEqual([x['Result'] for x in changes], ['Успех', 'Ошибка'])
        self.assertEqual(json.loads(changes[0]['Before'])['Name'], 'Тест')
        self.assertEqual(json.loads(changes[0]['After'])['Name'], 'Новый')

    def test_preset_restart_and_export(self):
        args = ['text=Сбой', 'pc=PC-1', 'provider=Display', 'code=4101',
                'sort=time', 'order=desc']
        self.run_cli('save-filter', '1', ' Драйвер ', *args)
        self.assertEqual(self.run_cli('filters'), ['Драйвер'])
        self.assertEqual(self.run_cli('search', '1', 'preset=драйвер'),
                         self.run_cli('search', '1', *args))
        self.run_cli('export', '1', 'view', 'filtered.csv', 'preset=Драйвер')
        self.assertEqual([r[0] for r in self.csv('filtered.csv')[1:]], ['19', '1'])
        self.run_cli('save-filter', '1', 'ДРАЙВЕР', 'level=1', fail=True)
        self.run_cli('update-filter', '1', 'Драйвер', 'level=1')
        self.assertEqual(self.run_cli('stats', '1', 'preset=Драйвер')['Metrics']['Всего'], 6)
        self.run_cli('delete-filter', 'Драйвер')
        self.assertEqual(self.run_cli('filters'), [])
        self.run_cli('search', '1', 'preset=Драйвер', fail=True)

    def test_preset_period_and_validation(self):
        self.run_cli('save-filter', '1', ' ', fail=True)
        self.run_cli('save-filter', '1', 'bad', 'level=256', fail=True)
        self.run_cli('save-filter', '1', 'all', 'provider=Display')
        self.run_cli('save-filter', '1', 'minute', 'from=2026-03-01T10:01:00Z',
                     'to=2026-03-01T10:02:00Z')
        self.assertEqual(len(self.run_cli('search', '1', 'preset=minute')['Rows']), 3)
        self.run_cli('import', 'Другой', ROOT / 'samples/input.json')
        self.assertEqual(len(self.run_cli('search', '2', 'preset=all')['Rows']), 1)
        self.run_cli('stats', '2', 'preset=minute', fail=True)
        self.run_cli('search', '1', 'preset=all', 'level=1', fail=True)

    def test_category_filter_and_groups(self):
        filters = ['category=дРАЙверы', 'provider=Display', 'code=4101']
        self.run_cli('save-filter', '1', 'Видео', *filters)
        summary = self.run_cli('stats', '1', 'preset=Видео')
        self.assertEqual(summary['Categories'], {'Драйверы': 6})
        self.assertEqual(summary['Groups'], [{'Key': {'Provider': 'Display', 'EventId': 4101}, 'Count': 6}])
        self.assertEqual(summary['Top'][0]['Count'], 3)  # 2 errors and 1 critical event
        self.assertEqual(self.run_cli('stats', '1', 'text=нет такого')['Top'], [])
        self.run_cli('search', '1', 'category=Нет', fail=True)

    def test_all_groups_and_filtered_top_ten(self):
        events = [dict(self.events[0], RecordNo=i+1, Provider=f'P{i%12:02}', EventId=i%12,
                       Level=2 if i < 13 else 4) for i in reversed(range(14))]
        data = dict(From='2026-03-01T10:00:00Z', To='2026-03-01T10:01:00Z', Events=events)
        (self.folder/'groups.json').write_text(json.dumps(data))
        self.run_cli('import', 'Группы', 'groups.json')
        summary = self.run_cli('stats', '2')
        self.assertEqual(len(summary['Groups']), 12)
        self.assertEqual(sum(g['Count'] for g in summary['Groups']), 14)
        self.assertEqual([g['Key']['EventId'] for g in summary['Top']], list(range(10)))
        self.assertEqual(self.run_cli('stats', '2', 'level=4')['Top'], [])
        self.run_cli('export', '2', 'stats', 'groups.csv')
        self.assertIn(['Частые ошибки', 'P00 / 0', '2'], self.csv('groups.csv'))

    def test_reference_categories_and_severity(self):
        sources = [('Microsoft-Windows-WHEA-Logger', 18, 'Оборудование'), ('Kernel-Power', 41, 'Система'),
                   ('Display', 4101, 'Драйверы'), ('Application Error', 1000, 'Приложения'),
                   ('Service Control Manager', 7031, 'Службы'), ('DNS Client Events', 1014, 'Сеть'),
                   ('Unknown', 9999, 'Прочее')]
        events = [dict(self.events[0], RecordNo=i+1, Provider=p, EventId=code, Level=3)
                  for i, (p, code, _) in enumerate(sources)]
        events.append(dict(events[0], RecordNo=8, Channel='Application'))
        data = dict(From='2026-03-01T10:00:00Z', To='2026-03-01T10:01:00Z', Events=events)
        (self.folder/'reference.json').write_text(json.dumps(data))
        self.run_cli('import', 'Эталон', 'reference.json')
        self.run_cli('analyze', '2', 'ref.db')
        with closing(sqlite3.connect(self.folder/'ref.db')) as db:
            rows = db.execute('select name,windows_level,severity from log_event join category using(category_id) order by record_no').fetchall()
        self.assertEqual([r[0] for r in rows[:7]], [c for _, _, c in sources])
        self.assertEqual(rows[0][1:], (3, 1))
        self.assertTrue(all(r[1:] == (3, 3) for r in rows[1:]))
        self.assertEqual(self.run_cli('stats', '2', 'level=3')['Metrics']['Критические'], 1)

    def test_no_manual_insert(self):
        event = dict(self.events[0], RecordNo=999)
        (self.folder/'row.json').write_text(json.dumps(event))
        for op in ('add', 'edit'):
            self.run_cli(op, '1', 'row.json', fail=True)
        self.assertEqual(len(self.run_cli('events', '1')), 36)
