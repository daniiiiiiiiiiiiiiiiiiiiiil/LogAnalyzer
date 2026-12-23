import json
import sqlite3
import subprocess
import tempfile
import unittest
from contextlib import closing
from pathlib import Path
from test_cli import DLL, batch


class Profiles(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.db = 'first.db'
        self.create(batch(0, 5, 10, 70))

    def work(self, *args, fail=False):
        result = subprocess.run(['dotnet', DLL, 'work', self.db, *map(str, args)],
                                cwd=self.root, capture_output=True, encoding='utf8', timeout=20)
        self.assertEqual(result.returncode, int(fail), result.stderr)
        if fail:
            self.assertTrue(result.stderr)
            return result.stderr
        return json.loads(result.stdout)

    def create(self, data, name='Demo'):
        (self.root/'input.json').write_text(json.dumps(data), encoding='utf8')
        return self.work('import', name, 'input.json')

    def test_repeat_rule_and_snapshot(self):
        self.work('save-profile', 1, 'Три', 3, 10, 4, 6, 2.5, 'provider=Display')
        self.assertFalse(self.work('analyze', 1, 'default.db')['Findings'])
        report = self.work('analyze', 1, 'short.db', 'Три')
        self.assertEqual(report['Findings'][0]['Count'], 3)
        with closing(sqlite3.connect(self.root/'short.db')) as db:
            rules = {k: json.loads(v) for k, v in db.execute('select kind,parameters_json from rule')}
        self.assertEqual(rules['REPEAT'], dict(count=3, seconds=10))
        self.assertEqual(rules['SPIKE'], dict(historyMinutes=4, minimum=6, z=2.5))
        self.work('update-profile', 1, 'Три', 3, 9, 4, 6, 2.5)
        self.assertFalse(self.work('analyze', 1, 'nine.db', 'Три')['Findings'])
        self.work('delete-filter', 'Три')
        self.work('remove', 1)
        (self.root/'short.db').unlink()
        run = self.work('run', 2)
        self.assertEqual(run['Settings']['Detection']['Seconds'], 10)
        self.assertEqual(run['Result'], report)
        self.assertEqual([r['Findings'] for r in self.work('runs')], [0, 1, 0])

    def test_spike_and_filters(self):
        key = self.create(batch(1, 60, 61, 62, 120, 121, 122, 123, 124), 'Spike')
        self.work('save-profile', key, 'Z', 20, 10, 2, 5, 3)
        result = self.work('analyze', key, 'spike.db', 'Z')
        self.assertEqual(result['Findings'][0]['Observed'], 3)
        self.work('update-profile', key, 'Z', 20, 10, 2, 5, 3.1)
        self.assertFalse(self.work('analyze', key, 'above.db', 'Z')['Findings'])
        self.work('update-filter', key, 'Z', 'level=1')
        self.assertEqual(self.work('profile', 'Z')['Detection']['Z'], 3.1)
        self.assertEqual(self.work('analyze', key, 'empty.db', 'Z')['Total'], 0)

    def test_transfer_between_workspaces(self):
        self.work('save-profile', 1, 'A', 3, 10, 3, 2, 1.5, 'sort=time', 'order=desc')
        self.work('export-profile', 'A', 'p.json')
        original = self.work('profile', 'A')
        self.assertEqual(json.loads((self.root/'p.json').read_text(encoding='utf8')), original)
        self.work('export-profile', 'A', 'p.json', fail=True)
        self.db = 'second.db'
        for command in ['list', 'history', 'runs', 'filters']:
            self.assertEqual(self.work(command), [])
        self.work('import-profile', 'B', 'p.json')
        self.work('import-profile', 'B', 'p.json', fail=True)
        self.assertEqual(self.work('profile', 'B'), original)
        self.db = 'first.db'
        self.assertEqual(self.work('filters'), ['A'])
        self.assertEqual(len(self.work('list')), 1)

    def test_invalid_profiles_and_failed_run(self):
        self.work('save-profile', 1, 'bad', 1, 0, 1, 0, 0, fail=True)
        self.work('import-profile', 'bad', 'input.json', fail=True)
        self.assertEqual(self.work('filters'), [])
        self.work('analyze', 1, 'input.json', fail=True)
        failure = self.work('run', 1)
        self.assertEqual(failure['Run']['Status'], 'FAILED')
        self.assertIn('уже существует', failure['Run']['Error'])
        self.assertIsNone(failure['Result'])
        self.assertEqual(self.work('list')[0]['Name'], 'Demo')

    def test_legacy_filter(self):
        with closing(sqlite3.connect(self.root/self.db)) as db:
            db.create_collation('TITLE', lambda a, b: (a > b) - (a < b))
            db.execute("INSERT INTO saved_filter VALUES(?,?)",
                       ('legacy', json.dumps(dict(Sort='number', Provider='Display'))))
            db.commit()
        self.assertEqual(self.work('profile', 'legacy')['Detection']['Count'], 5)
        self.assertEqual(self.work('search', 1, 'preset=legacy')['Rows'][0]['Provider'], 'Display')

    def test_foreign_db_not_modified(self):
        self.db = 'other.db'
        with closing(sqlite3.connect(self.root/self.db)) as db:
            db.execute('create table unrelated(id integer)')
        self.work('list', fail=True)
        with closing(sqlite3.connect(self.root/self.db)) as db:
            self.assertEqual(db.execute("select name from sqlite_master where type='table'").fetchall(),
                             [('unrelated',)])

    def test_import_validation(self):
        self.work('save-profile', 1, 'source', 3, 10, 4, 6, 2.5)
        profile = self.work('profile', 'source')
        for field, value in [('Version', 2), ('Detection', {'Count': 0}), ('Filter', None)]:
            (self.root/'bad.json').write_text(json.dumps({**profile, field: value}))
            self.work('import-profile', 'bad', 'bad.json', fail=True)
        self.assertEqual(self.work('filters'), ['source'])
