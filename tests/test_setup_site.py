"""Exercise setup discovery for clean, interrupted and already provisioned school VMs."""
from pathlib import Path
import json
from runpy import run_path
from tempfile import TemporaryDirectory
import unittest
from subprocess import CompletedProcess
from unittest.mock import patch

discovery = run_path(str(Path(__file__).resolve().parents[1] / 'src/Scm.Cli/Assets/inspect-site.py'))
inspect_site = discovery['inspect_site']


class SetupSiteTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.record, self.database, self.panel = (root / name for name in ('site.json', 'sam.ldb', 'panel'))
        self.settings = {'realm': 'school.test', 'workgroup': 'School', 'dns forwarder': '192.168.1.1'}

    def inspect(self):
        return inspect_site(self.record, self.database, self.panel, self.settings.__getitem__)

    def test_new_and_interrupted_install(self):
        self.settings.clear()
        self.assertEqual(self.inspect(), {'provisioned': False})
        saved = {'realm': 'EXAMPLE.TEST', 'domain': 'EXAMPLE', 'dns_forwarder': '10.0.0.1'}
        self.record.write_text(json.dumps(saved))
        self.assertEqual(self.inspect(), {**saved, 'provisioned': False})

    def test_legacy_school_install_uses_samba(self):
        self.database.touch()
        self.panel.mkdir()
        self.assertEqual(self.inspect(), {'realm': 'SCHOOL.TEST', 'domain': 'SCHOOL',
                                          'dns_forwarder': '192.168.1.1', 'provisioned': True})

    def test_unrelated_controller_and_conflicting_state(self):
        self.database.touch()
        with self.assertRaises(SystemExit):
            self.inspect()
        self.record.write_text('{"realm":"OTHER.TEST"}')
        with self.assertRaises(SystemExit):
            self.inspect()


class TeacherSuggestionTests(unittest.TestCase):
    def test_existing_teacher_or_available_new_login(self):
        for group, users, expected in [
            ('Teacher02', None, 'teacher02'),
            ('teacher02\nteacher03', None, None),
            ('', 'Administrator', 'teacher01'),
            ('', 'Administrator\nTEACHER01', None),
            ('', None, None),
        ]:
            with self.subTest(group=group, users=users):
                replies = [CompletedProcess([], 0, group), CompletedProcess([], int(users is None), users)]
                with patch('subprocess.run', side_effect=replies):
                    self.assertEqual(discovery['teacher_suggestion'](), expected)


if __name__ == '__main__':
    unittest.main()
