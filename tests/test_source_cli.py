"""Exercise an ordinary source build with no VM, release bundle or Windows executable."""
import os
import platform
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
dotnet = shutil.which('dotnet')
if not dotnet:
    raise SystemExit('Install the SDK from global.json.')

with tempfile.TemporaryDirectory() as directory:
    build = Path(directory) / 'cli'
    subprocess.run([dotnet, 'build', 'src/Scm.Cli', '-o', build], cwd=root, check=True)
    env = dict(os.environ, PATH=directory, NO_COLOR='1')
    def invoke(*args, cwd=root, environment=env):
        return subprocess.run([dotnet, build / 'scm.dll', *args], env=environment, cwd=cwd,
                              stdin=subprocess.DEVNULL, capture_output=True, text=True,
                              encoding='utf-8', timeout=100)

    assert invoke('--help').returncode == 0
    check = invoke('setup', '--check')
    assert check.returncode == 1 and 'Multipass' in check.stdout, check
    assert 'Серверний архів' not in check.stdout and 'Бракує scm.exe' not in check.stdout, check.stdout
    host = (sys.platform, platform.machine().lower())
    arch = {('darwin', 'arm64'): 'arm64', ('win32', 'amd64'): 'amd64'}.get(host)
    if arch:
        checkout = Path(directory) / 'test checkout'
        (checkout / 'deploy').mkdir(parents=True)
        helper = checkout / 'deploy/dev-setup.py'
        helper.write_text("import sys\nprint('|'.join(sys.argv[1:]))\nsys.exit(37)\n")
        install = invoke('setup', cwd=checkout)
        assert install.returncode == 1 and '.sha256' in install.stdout, install
        version = ET.parse(root / 'Directory.Build.props').findtext('.//Version')
        archive = checkout / 'out' / f'scm-{version}-{arch}.tar.gz'
        archive.parent.mkdir()
        archive.touch()
        Path(str(archive) + '.sha256').touch()
        install = invoke('setup', '--instance', 'school-dev', cwd=checkout, environment=os.environ)
        assert install.returncode == 37 and f'{archive}|--instance|school-dev' in install.stdout, install
    else:
        install = invoke('setup')
        assert install.returncode == 1 and 'Multipass' in install.stdout, install
print('Source CLI help, host checks and setup entry point passed.')
