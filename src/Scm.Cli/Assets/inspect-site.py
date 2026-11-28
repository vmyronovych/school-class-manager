"""Read setup inputs on the guest before the wizard prompts for them."""
import json
from pathlib import Path
import subprocess
import socket
import re


def inspect_site(record, database, panel, parameter):
    site = json.loads(record.read_text()) if record.exists() else {}
    site['provisioned'] = database.exists()
    if site['provisioned']:
        if not record.exists() and not panel.is_dir():
            raise SystemExit('На VM уже є інший контролер домену. Виберіть окрему VM.')
        for key, name in [('realm', 'realm'), ('domain', 'workgroup')]:
            value = parameter(name).upper()
            if not value or (key in site and site[key].upper() != value):
                raise SystemExit('Перевірте назви домену в Samba та у збережених параметрах майстра.')
            site[key] = value
        dns = parameter('dns forwarder')
        if 'dns_forwarder' in site and site['dns_forwarder'] != dns:
            raise SystemExit('Адреса DNS у Samba відрізняється від збереженої. Перевірте конфігурацію сервера.')
        site['dns_forwarder'] = dns
    return site


def samba_parameter(name):
    result = subprocess.run(['testparm', '-s', '--parameter-name=' + name],
                            text=True, capture_output=True)
    if result.returncode:
        raise SystemExit(f'Не вдалося прочитати параметр Samba «{name}». {result.stderr.strip()}')
    return result.stdout.strip()


if __name__ == '__main__':
    site = inspect_site(Path('/var/lib/scm-setup/site.json'),
                        Path('/var/lib/samba/private/sam.ldb'),
                        Path('/etc/scm-panel'), samba_parameter)
    if site['provisioned']:
        group = subprocess.run(['samba-tool', 'group', 'listmembers', 'vchyteli'],
                               text=True, capture_output=True)
        members = group.stdout.lower().splitlines()
        if group.returncode == 0 and len(members) == 1 and re.fullmatch(r'[a-z][a-z0-9._-]{0,19}', members[0]):
            site['teacher'] = members[0]
        if 'address' not in site:
            try:
                ips = set(socket.gethostbyname_ex('school-server.' + site['realm'])[2])
            except socket.gaierror:
                ips = set()
            if len(ips) == 1:
                site['resolved_address'] = ips.pop()
    print(json.dumps(site))
