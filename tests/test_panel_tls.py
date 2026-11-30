"""Exercise the certificate lifecycle with OpenSSL outside the system certificate stores."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


class PanelTlsTests(unittest.TestCase):
    def test_add_school_ip_to_existing_certificate_and_keep_trust_on_rerun(self):
        source = Path(__file__).resolve().parents[1] / 'deploy/server/panel-tls.sh'
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            state = root / 'site.json'
            script = root / 'panel-tls.sh'
            script.write_text(source.read_text().replace('/etc/scm-panel', folder)
                              .replace('/var/lib/scm-setup/site.json', str(state)))
            for name, body in {'hostname': 'case "$1" in -d) echo school.test;; -f) echo school-server.school.test;; esac',
                               'chown': ':', 'flock': ':', 'systemctl': 'exit 1'}.items():
                command = root / name
                command.write_text('#!/bin/sh\n' + body)
                command.chmod(0o755)
            env = dict(os.environ, PATH=folder + os.pathsep + os.environ['PATH'])

            def issue():
                subprocess.run(['bash', script], env=env, check=True, capture_output=True)
                return (root / 'server.crt').read_bytes()

            old = issue()
            ca = (root / 'lab-ca.crt').read_bytes()
            state.write_text(json.dumps({'address': '192.0.2.11'}))
            current = issue()
            self.assertNotEqual(old, current)
            self.assertEqual(current, issue())
            self.assertEqual(ca, (root / 'lab-ca.crt').read_bytes())
            for option, identity, valid in [('-verify_hostname', 'school-server.school.test', True),
                                            ('-verify_ip', '192.0.2.11', True), ('-verify_ip', '192.0.2.12', False)]:
                result = subprocess.run(['openssl', 'verify', '-CAfile', root / 'lab-ca.crt', option, identity,
                                         root / 'server.crt'], capture_output=True)
                self.assertEqual(result.returncode == 0, valid)


if __name__ == '__main__':
    unittest.main()
