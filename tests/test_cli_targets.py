"""Check actual MSBuild inputs when cross-publishing on any development OS."""
import json
import subprocess
from pathlib import Path

project = Path(__file__).resolve().parents[1] / 'src/Scm.Cli'
for rid, platform, workstation in [('osx-arm64', 'MacOS', False),
                                  ('win-x64', 'Windows', False),
                                  ('win-x64', 'Windows', True)]:
    raw = subprocess.check_output(['dotnet', 'msbuild', str(project), '-p:RuntimeIdentifier=' + rid,
                                   '-p:ScmWorkstationOnly=' + str(workstation).lower(),
                                   '-getItem:Compile,EmbeddedResource'])
    items = json.loads(raw)['Items']
    paths = {Path(item['FullPath']).relative_to(project).as_posix()
             for group in items.values() for item in group}
    platform_paths = {p for p in paths if p.startswith('Platforms/')}
    assert platform_paths and all(p.startswith(f'Platforms/{platform}/') for p in platform_paths), paths
    assets = {Path(p).name for p in paths if Path(p).suffix in ('.ps1', '.sh', '.py')}
    if workstation:
        assert assets == {'join.ps1'} and 'SetupCommand.cs' not in paths, paths
    else:
        assert {'inspect-site.py', 'setup.py'} <= assets and 'SetupCommand.cs' in paths, paths
        assert ('panel-dns.ps1' if platform == 'Windows' else 'panel-dns.sh') in assets, assets
    assert ('Platforms/Windows/JoinCommand.cs' in paths) == (platform == 'Windows'), paths
print('Platform-specific sources and embedded resources verified for all three CLI binaries.')
