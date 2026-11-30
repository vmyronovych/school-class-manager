"""Run the current CLI source against a verified server bundle, without a distribution ZIP."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from cli_build import PROJECT, ServerBundle


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path, help='Server tar.gz with its adjacent .sha256 file')
    parser.add_argument('--check', action='store_true', help='Check the integration inputs and host, then exit')
    parser.add_argument('--instance', default='school-server', help='Multipass VM for the test')
    args = parser.parse_args()
    try:
        bundle = ServerBundle.read(args.bundle)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    with tempfile.TemporaryDirectory() as folder:
        stage = Path(folder)
        # A workstation needs a standalone Windows CLI even when the developer uses a Mac.
        bundle.publish_cli('win-x64', stage / 'windows', workstation=True)
        (stage / 'windows/scm.exe').replace(stage / 'scm.exe')
        try:
            os.link(bundle.path, stage / bundle.path.name)
        except OSError:
            shutil.copyfile(bundle.path, stage / bundle.path.name)
        # Keep generated workstation kits outside the source tree tracked by Git.
        working = PROJECT.parents[1] / 'out/dev'
        working.mkdir(parents=True, exist_ok=True)
        command = ['dotnet', 'run', '--project', PROJECT, '--no-launch-profile',
                   '-p:UseAppHost=false', '-p:AppendTargetFrameworkToOutputPath=false',
                   '-p:OutputPath=' + str(stage), '-p:RunWorkingDirectory=' + str(working), *bundle.properties(),
                   '--', 'setup', '--instance', args.instance]
        if args.check:
            command.append('--check')
        return subprocess.run(command, cwd=working).returncode


if __name__ == '__main__':
    raise SystemExit(main())
