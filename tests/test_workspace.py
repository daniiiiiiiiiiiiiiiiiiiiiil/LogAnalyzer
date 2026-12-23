import json
import sqlite3
import subprocess
import tempfile
import unittest
from contextlib import closing
from pathlib import Path
from test_cli import DLL, batch


class WorkspaceTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.db = self.folder / 'work.db'

    def write(self, data):
        path = self.folder / 'data.json'
        path.write_text(json.dumps(data), encoding='utf8')
        return path

    def work(self, *args, error=None):
        result = subprocess.run(['dotnet', DLL, 'work', self.db, *map(str, args)],
                                cwd=self.folder, capture_output=True, encoding='utf-8', timeout=20)
        if error:
            self.assertEqual(result.returncode, 1)
            self.assertIn(error, result.stderr)
        else:
            self.assertEqual(result.returncode, 0, result.stderr)
            return json.loads(result.stdout)

    def test_restart_edit_and_cascade(self):
        key = self.work('import', 'Первый', self.write(batch()))
        self.work('rename', key, 'Второй')
        self.assertEqual(self.work('list', 'ВТОР')[0], self.work('get', key))
        event = batch(0)['Events'][0]
        self.work('add', key, self.write(event))
        event.update(Message='Ошибка', Level=1)
        self.work('edit', key, self.write(event))
        self.assertEqual(self.work('event', key, 1)['Message'], 'Ошибка')
        self.assertEqual(len(self.work('events', key, 'ОШИБ', 1)), 1)
        self.assertEqual(self.work('events', key, '', 2), [])
        self.work('delete', key, 1)
        self.work('event', key, 1, error='не найдена')
        self.work('add', key, self.write(event))
        self.work('remove', key)
        self.work('add', key, self.write(event), error='не найден')
        with closing(sqlite3.connect(self.db)) as db:
            self.assertEqual(db.execute('select count(*) from entry').fetchone()[0], 0)
            self.assertFalse(db.execute('pragma foreign_key_check').fetchall())

    def test_rollback_and_boundaries(self):
        self.work('import', 'A', self.write(batch(0, 3600)), error='вне периода')
        self.assertEqual(self.work('list'), [])
        key = self.work('import', 'A', self.write(batch(0)))
        self.work('import', ' a ', self.write(batch()), error='используется')
        self.work('rename', key, ' ', error='Название')
        event = batch(0)['Events'][0]
        self.work('add', key, self.write(event), error='используется')
        event.update(EventId=65536)
        self.work('edit', key, self.write(event), error='Недопустимые')
        self.assertEqual(self.work('event', key, 1)['EventId'], 4101)

    def test_provider_case_and_snapshot(self):
        data = batch(0, 12, 23, 38, 60)
        data['Events'][1]['Provider'] = 'DISPLAY'
        key = self.work('import', 'PC', self.write(data))
        report = self.work('analyze', key, 'snapshot.db')
        self.assertEqual(report['Findings'][0]['Count'], 5)
        self.assertEqual([g['Count'] for g in report['Top']], [5])
        self.work('delete', key, 1)
        self.assertFalse(self.work('analyze', key, 'after.db')['Findings'])
        with closing(sqlite3.connect(self.folder / 'snapshot.db')) as db:
            self.assertEqual(db.execute('select count(*) from anomaly_event').fetchone()[0], 5)

    def test_report_is_not_a_workspace(self):
        key = self.work('import', 'Test', self.write(batch(0)))
        report = self.folder / 'finished.db'
        self.work('analyze', key, report)
        original = report.read_bytes()
        self.work('analyze', key, report, error='уже существует')
        self.db = report
        self.work('list', error='рабочую базу')
        self.assertEqual(report.read_bytes(), original)

    def test_isolation_and_failed_update(self):
        first = self.work('import', 'A', self.write(batch(0)))
        second = self.work('import', 'B', self.write(batch(1)))
        event = batch(2)['Events'][0]
        self.work('edit', first, self.write(dict(event, RecordNo=2)), error='не найдены')
        self.work('edit', first, self.write(dict(event, Provider='Disk')))
        self.assertEqual(self.work('event', second, 1)['Provider'], 'Display')
        self.work('events', first, '', 256, error='Уровень')
        self.work('remove', first)
        self.assertEqual(len(self.work('events', second)), 1)

    def test_utf8_output_and_errors(self):
        title = 'Сеанс №1 — проверка 🧪'
        key = self.work('import', title, self.write(batch(0)))
        self.assertEqual(self.work('get', key)['Name'], title)
        self.work('import', 'Другой', self.write(batch(3600)), error='Время вне периода сеанса')

    def test_archive_restart_search_and_restore(self):
        key = self.work('import', 'Журнал', self.write(batch(0, 1)))
        self.work('archive', key, error='подтверждения')
        self.work('archive', key, '--yes')
        self.assertEqual(self.work('list'), [])
        archived = self.work('list', 'ЖУР', 'archived')
        self.assertEqual([x['Id'] for x in archived], [key])
        self.assertTrue(archived[0]['ArchivedUtc'])
        self.assertEqual(len(self.work('archived-events', key)), 2)
        self.work('restore', key, error='подтверждения')
        self.work('restore', key, '--yes')
        self.assertIsNone(self.work('get', key)['ArchivedUtc'])
        self.assertEqual(len(self.work('events', key)), 2)

    def test_archive_duplicate_and_audit(self):
        key = self.work('import', 'A', self.write(batch()))
        self.work('archive', key, '--yes')
        self.work('archive', key, '--yes', error='уже в архиве')
        actions = self.work('history', '', 'Архивирование')
        self.assertEqual([a['Result'] for a in actions], ['Ошибка', 'Успех'])
        self.assertTrue(json.loads(actions[1]['After'])['ArchivedUtc'])
        self.work('restore', key, '--yes')
        self.work('restore', key, '--yes', error='уже активен')
        self.assertEqual(self.work('history', '', 'Восстановление')[1]['ObjectId'], str(key))

    def test_archive_rejects_running_analysis(self):
        key = self.work('import', 'A', self.write(batch(0)))
        self.work('analyze', key, 'result.db')
        with closing(sqlite3.connect(self.db)) as db:
            db.execute("update analysis_run set status='RUNNING',finished_utc=null")
            db.commit()
        self.work('archive', key, '--yes', error='незавершённый')
        self.assertEqual(self.work('list')[0]['Id'], key)

    def test_archive_conflict(self):
        key = self.work('import', 'Один', self.write(batch(0)))
        self.work('archive', key, '--yes')
        other = self.work('import', 'ОДИН', self.write(batch()))
        self.work('restore', key, '--yes', error='занято')
        self.assertEqual(self.work('list')[0]['Id'], other)
        self.assertEqual(len(self.work('list', 'один', 'all')), 2)
        self.work('restore', key, '--yes', 'Два')
        self.assertEqual(self.work('get', key)['Name'], 'Два')

    def test_archived_operations_and_snapshot(self):
        key = self.work('import', 'A', self.write(batch(0, 1, 2, 3, 4)))
        report = self.work('analyze', key, 'original.db')
        snapshot = (self.folder/'original.db').read_bytes()
        self.work('archive', key, '--yes')
        event = self.write(batch(1)['Events'][0])
        for operation, *args in [('rename', 'B'), ('remove',), ('add', event), ('edit', event),
                                 ('delete', 1), ('stats',), ('search',), ('analyze', 'new.db'),
                                 ('export', 'all', 'new.csv')]:
            self.work(operation, key, *args, error='в архиве')
        self.assertFalse((self.folder/'new.db').exists())
        self.assertFalse((self.folder/'new.csv').exists())
        self.assertEqual(self.work('run', 1)['Result'], report)
        self.assertEqual((self.folder/'original.db').read_bytes(), snapshot)
        actions = self.work('history', 'Событие', 'Создание')
        self.assertEqual([x['Result'] for x in actions], ['Ошибка'] + ['Успех'] * 5)

    def test_restore_revalidates_rows(self):
        key = self.work('import', 'A', self.write(batch(0)))
        self.work('archive', key, '--yes')
        with closing(sqlite3.connect(self.db)) as db:
            db.execute("update entry set payload=json_set(payload,'$.Time','2030-01-01T00:00:00Z')")
            db.commit()
        self.work('restore', key, '--yes', error='Некорректное событие')
        self.assertEqual(len(self.work('list', '', 'archived')), 1)

    def test_upgrade_preserves_ids_and_links(self):
        data = batch(0)
        with closing(sqlite3.connect(self.db)) as db:
            db.executescript("""
                CREATE TABLE draft(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT UNIQUE,
                                   from_utc TEXT, to_utc TEXT);
                CREATE TABLE entry(draft_id INTEGER REFERENCES draft(id) ON DELETE CASCADE,
                                   number INTEGER, payload TEXT, PRIMARY KEY(draft_id,number));
            """)
            db.execute("insert into draft values(1,'old',?,?)", (data['From'], data['To']))
            db.execute("insert into entry values(1,1,?)", (json.dumps(data['Events'][0]),))
            db.execute("update sqlite_sequence set seq=7 where name='draft'")
            db.commit()
        self.assertEqual(len(self.work('events', 1)), 1)
        self.assertEqual(self.work('history'), [])
        self.assertEqual(self.work('import', 'new', self.write(batch())), 8)
        with closing(sqlite3.connect(self.db)) as db:
            self.assertFalse(db.execute('pragma foreign_key_check').fetchall())

    def test_archive_report_drilldown(self):
        key = self.work('import', 'A', self.write(batch(0, 1, 2, 3, 4, 100)))
        self.work('analyze', key, 'result.db')
        self.work('archive', key, '--yes')
        self.assertEqual(len(self.work('report-events', 1)), 6)
        self.assertEqual([x['RecordNo'] for x in self.work('report-events', 1, 1)], [1, 2, 3, 4, 5])
        self.work('report-events', 1, 42, error='Аномалия не найдена')
        (self.folder/'result.db').unlink()
        self.work('report-events', 1, error='отсутствует')
        self.assertEqual(self.work('run', 1)['Result']['Total'], 6)
