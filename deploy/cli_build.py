"""Inputs shared by the CLI development launcher and the release packager."""
from dataclasses import dataclass
import hashlib
from pathlib import Path
import re
import subprocess
import tarfile

PROJECT = Path(__file__).resolve().parents[1] / 'src/Scm.Cli'


@dataclass(frozen=True)
class ServerBundle:
    path: Path
    version: str
    architecture: str
    digest: str
    agent_digest: str

    @classmethod
    def read(cls, path):
        path = path.resolve()
        with path.open('rb') as stream:
            digest = hashlib.file_digest(stream, 'sha256').hexdigest()
        if Path(str(path) + '.sha256').read_text().split() != [digest, path.name]:
            raise ValueError('Server archive checksum mismatch.')
        with tarfile.open(path) as archive:
            version = archive.extractfile('./VERSION').read().decode().strip()
            arch = archive.extractfile('./architecture').read().decode().strip()
            if (not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version) or arch not in ('amd64', 'arm64')
                    or path.name != f'scm-{version}-{arch}.tar.gz'):
                raise ValueError('Unexpected server package.')
            with archive.extractfile(f'./ScmAgent-{version}-x64.msi') as msi:
                agent_hash = hashlib.file_digest(msi, 'sha256').hexdigest()
        return cls(path, version, arch, digest, agent_hash)

    def properties(self):
        return ['-p:Version=' + self.version, '-p:ScmBundleHash=' + self.digest,
                '-p:ScmAgentHash=' + self.agent_digest, '-p:ScmBundleArchitecture=' + self.architecture]

    def publish_cli(self, rid, target, *, workstation=False):
        if workstation and rid != 'win-x64':
            raise ValueError('The workstation CLI requires win-x64.')
        subprocess.run(['dotnet', 'publish', PROJECT, '-c', 'Release', '-r', rid,
                        '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:DebugType=None',
                        '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
                        *self.properties(), '-p:ScmWorkstationOnly=' + str(workstation).lower(), '-o', target], check=True)
        return target / ('scm.exe' if rid == 'win-x64' else 'scm')
