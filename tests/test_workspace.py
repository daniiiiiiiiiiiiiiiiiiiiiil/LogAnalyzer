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
