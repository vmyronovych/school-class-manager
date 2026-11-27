"""Build an offline administrator kit from the exact server archive it will install."""
import argparse
import hashlib
from pathlib import Path
import re
import subprocess
import tarfile
import tempfile
import zipfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    parser.add_argument('rid', choices=['win-x64', 'osx-arm64'])
    args = parser.parse_args()
    bundle = args.bundle.resolve()
    digest = hashlib.sha256(bundle.read_bytes()).hexdigest()
    if bundle.with_suffix('.gz.sha256').read_text().split() != [digest, bundle.name]:
        parser.error('Server archive checksum mismatch.')
    with tarfile.open(bundle) as archive:
        version = archive.extractfile('./VERSION').read().decode().strip()
        arch = archive.extractfile('./architecture').read().decode().strip()
        if (not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version) or arch not in ('amd64', 'arm64')
                or bundle.name != f'scm-{version}-{arch}.tar.gz'):
            parser.error('Unexpected server package.')
        msi = f'ScmAgent-{version}-x64.msi'
        agent_hash = hashlib.sha256(archive.extractfile('./' + msi).read()).hexdigest()
    root = Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory() as folder:
        clients = {}
        for rid in dict.fromkeys((args.rid, 'win-x64')):
            target = Path(folder) / rid
            subprocess.run(['dotnet', 'publish', root / 'src/Scm.Cli', '-c', 'Release', '-r', rid,
                            '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:DebugType=None',
                            '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
                            '-p:Version=' + version, '-p:ScmBundleHash=' + digest, '-p:ScmAgentHash=' + agent_hash,
                            '-p:ScmBundleArchitecture=' + arch, '-o', target], check=True)
            name = 'scm.exe' if rid == 'win-x64' else 'scm'
            clients[name] = target / name
        destination = bundle.parent / f'scm-setup-{version}-{args.rid}.zip'
        with tempfile.NamedTemporaryFile(dir=destination.parent, delete=False) as stage:
            temporary = Path(stage.name)
        try:
            with zipfile.ZipFile(temporary, 'w') as package:
                for name, path in clients.items():
                    package.write(path, name)
                package.write(bundle, bundle.name)
                package.write(root / 'docs/install.md', 'START.md')
                package.write(root / 'docs/operations.md', 'operations.md')
            temporary.chmod(0o644)
            temporary.replace(destination)
        finally:
            temporary.unlink(missing_ok=True)
        print(destination)


if __name__ == '__main__':
    main()
