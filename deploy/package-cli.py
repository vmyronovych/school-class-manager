"""Build an offline administrator kit from the exact server archive it will install."""
import argparse
from pathlib import Path
import tempfile
import zipfile

from cli_build import ServerBundle


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    parser.add_argument('rid', choices=['win-x64', 'osx-arm64'])
    args = parser.parse_args()
    try:
        bundle = ServerBundle.read(args.bundle)
        if bundle.architecture != {'win-x64': 'amd64', 'osx-arm64': 'arm64'}[args.rid]:
            parser.error('The server archive architecture must match the administrator kit.')
    except (OSError, ValueError) as error:
        parser.error(str(error))
    root = Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory() as folder:
        clients = {}
        for rid in dict.fromkeys((args.rid, 'win-x64')):
            exe = bundle.publish_cli(rid, Path(folder) / rid, workstation=rid != args.rid)
            clients[exe.name] = exe
        destination = bundle.path.parent / f'scm-setup-{bundle.version}-{args.rid}.zip'
        with tempfile.NamedTemporaryFile(dir=destination.parent, delete=False) as stage:
            temporary = Path(stage.name)
        try:
            with zipfile.ZipFile(temporary, 'w') as package:
                for name, path in clients.items():
                    package.write(path, name)
                package.write(bundle.path, bundle.path.name)
                package.write(root / 'docs/install.md', 'START.md')
                operations = (root / 'docs/operations.md').read_text(encoding='utf-8')
                package.writestr('operations.md', operations.replace('](install.md#', '](START.md#'))
            temporary.chmod(0o644)
            temporary.replace(destination)
        finally:
            temporary.unlink(missing_ok=True)
        print(destination)


if __name__ == '__main__':
    main()
