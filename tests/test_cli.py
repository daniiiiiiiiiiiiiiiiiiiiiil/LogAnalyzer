"""Black-box checks against the built .NET executable and its SQLite files."""
import json
import sqlite3
import subprocess
import tempfile
import unittest
from contextlib import closing
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT / 'src/LogAnalyzer/bin/Debug/net10.0/LogAnalyzer.dll'
START = datetime(2026, 1, 1, tzinfo=timezone.utc)


def stamp(seconds):
    return (START + timedelta(seconds=seconds)).isoformat()


def batch(*seconds):
    return dict(From=stamp(0), To=stamp(3600), Events=[
        dict(RecordNo=i+1, Time=stamp(s), Computer='PC', Provider='Display', EventId=4101, Level=2)
        for i, s in enumerate(seconds)])


class Analyzer(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.db = self.folder / 'result.db'

    def cli(self, *args, fail=False):
        result = subprocess.run(['dotnet', DLL, *args], cwd=self.folder, capture_output=True, encoding='utf-8', timeout=20)
        if fail:
            self.assertEqual(result.returncode, 1)
            self.assertTrue(result.stderr)
            self.assertFalse(list(self.folder.glob('*.tmp*')))
            return
        self.assertEqual(result.returncode, 0, result.stderr)
        with closing(sqlite3.connect(self.db)) as db:
            self.assertEqual(db.execute('pragma foreign_key_check').fetchall(), [])
            self.assertEqual(db.execute('select status from analysis_session').fetchone(), ('DONE',))
        return json.loads(result.stdout)

    def analyze(self, data, search='', fail=False):
        (self.folder/'input.json').write_text(json.dumps(data), encoding='utf8')
        result = self.cli('json', 'input.json', self.db, search, fail=fail)
        if fail:
            self.assertFalse(self.db.exists())
        return result

    def test_01_repeat(self):
        r = self.cli('demo', 'repeat', self.db)
        self.assertEqual(r['Categories'], {'Драйверы': 5})
        self.assertEqual(r['Findings'][0]['Kind'], 'REPEAT')
        with closing(sqlite3.connect(self.db)) as db:
            self.assertEqual(db.execute('select count(*) from anomaly_event').fetchone()[0], 5)

    def test_02_spike(self):
        r = self.cli('demo', 'spike', self.db)
        self.assertEqual(r['Total'], 130)
        self.assertEqual([(a['Kind'], a['Observed'], a['Count']) for a in r['Findings']], [('SPIKE', 3, 10)])

    def test_03_search(self):
        data = batch(0, 1)
        data['Events'][1]['Provider'] = 'Alien'
        r = self.analyze(data, 'ALi')
        self.assertEqual((r['Total'], r['Visible'], r['Categories']), (2, 1, {'Прочее': 1}))

    def test_04_merge(self):
        self.assertEqual([x['Count'] for x in self.analyze(batch(61, 0, 15, 30, 45, 60))['Findings']], [6])

    def test_05_duplicate(self):
        data = batch(1, 2)
        data['Events'][1]['RecordNo'] = 1
        self.analyze(data, fail=True)

    def test_06_invalid_event(self):
        data = batch(1)
        data['Events'][0]['EventId'] = -1
        self.analyze(data, fail=True)

    def test_07_period(self):
        self.analyze(dict(batch(), To=stamp(-1)), fail=True)

    def test_08_empty(self):
        r = self.analyze(batch())
        self.assertEqual((r['Total'], r['Findings']), (0, []))

    def test_09_inclusive(self):
        self.assertEqual(len(self.analyze(batch(60, 3, 2, 1, 0))['Findings']), 1)

    def test_10_outside(self):
        self.assertFalse(self.analyze(batch(0, 1, 2, 3, 60.001))['Findings'])

    def test_11_constant(self):
        r = self.analyze(batch(*([1800]*10)))
        self.assertEqual([x['Kind'] for x in r['Findings']], ['REPEAT'])

    def test_12_missing(self):
        self.cli('json', 'missing.json', self.db, fail=True)
        self.assertFalse(self.db.exists())

    def test_13_existing(self):
        self.analyze(batch(1))
        original = self.db.read_bytes()
        self.cli('demo', 'repeat', self.db, fail=True)
        self.assertEqual(original, self.db.read_bytes())

    def test_14_isolation(self):
        data = batch(1, 2, 3, 4, 5, 6)
        data['Events'][4]['Computer'] = 'Other'
        data['Events'][5]['Level'] = 3
        self.assertFalse(self.analyze(data)['Findings'])

    def test_15_no_history(self):
        r = self.analyze(batch(1, *([1200]*10)))
        self.assertEqual([x['Kind'] for x in r['Findings']], ['REPEAT'])

    def test_16_half_open(self):
        self.assertEqual(self.analyze(batch(-1, 0, 3600))['Total'], 1)

    def test_17_minimum(self):
        r = self.analyze(batch(0, *([1800]*9)))
        self.assertEqual([x['Kind'] for x in r['Findings']], ['REPEAT'])

    def test_18_null(self):
        self.analyze(dict(batch(), Events=[None]), fail=True)

    def test_19_timezone(self):
        data = batch(0)
        data['Events'][0]['Time'] = '2026-01-01T00:00:00'
        self.analyze(data, fail=True)

    def test_20_distinct_providers(self):
        data = batch(0, 1, 2, 3, 4)
        data['Events'][0]['Provider'] = 'Disk'
        self.assertFalse(self.analyze(data)['Findings'])
