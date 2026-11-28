"""Exercise an ordinary source build with no VM, release bundle or Windows executable."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
dotnet = shutil.which('dotnet')
if not dotnet:
    raise SystemExit('Install the SDK from global.json.')

with tempfile.TemporaryDirectory() as directory:
    build = Path(directory) / 'cli'
    subprocess.run([dotnet, 'build', 'src/Scm.Cli', '-o', build], cwd=root, check=True)
    env = dict(os.environ, PATH=directory, NO_COLOR='1')
    def invoke(*args):
        return subprocess.run([dotnet, build / 'scm.dll', *args], env=env, cwd=root,
                              stdin=subprocess.DEVNULL, capture_output=True, text=True,
                              encoding='utf-8', timeout=100)

    assert invoke('--help').returncode == 0
    check = invoke('setup', '--check')
    assert check.returncode == 1 and 'Multipass' in check.stdout, check
    assert 'Серверний архів' not in check.stdout and 'Бракує scm.exe' not in check.stdout, check.stdout
    install = invoke('setup')
    assert install.returncode == 1 and 'deploy/dev-setup.py' in install.stdout, install
print('Source CLI help, host checks and deployment instructions passed.')
