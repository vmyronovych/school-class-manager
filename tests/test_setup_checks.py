"""Regression check against the packaged CLI. Run on its target OS."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

exe = Path(sys.argv[1]).resolve()
with tempfile.TemporaryDirectory() as temp:
    empty = Path(temp)
    local = empty / exe.name
    shutil.copy2(exe, local)
    # Neither the server archive nor Multipass is available. The regular wizard
    # must report both, finish without prompting, and leave the workspace intact.
    env = dict(os.environ, PATH=str(empty), NO_COLOR='1')
    for args in (['setup'], ['setup', '--check']):
        result = subprocess.run([local, *args], cwd=temp, env=env, stdin=subprocess.DEVNULL,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding='utf-8',
                                errors='replace', timeout=100)
        assert result.returncode == 1, result.stdout
        assert 'архів' in result.stdout and 'Multipass' in result.stdout, result.stdout
        assert result.stdout.count('Блокує') >= 2, result.stdout
        assert 'Створити Ubuntu VM' not in result.stdout, result.stdout
        assert list(empty.iterdir()) == [local]
print('Both independent blockers reported before setup.')
