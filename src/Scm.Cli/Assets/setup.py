"""Install the pinned school release on a dedicated Multipass guest. Run via scm setup."""
import argparse
import fcntl
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tarfile
import tempfile


def run(*args):
    subprocess.run(args, check=True)


def output(*args):
    return subprocess.check_output(args, text=True).strip()


def stop(message):
    raise SystemExit(message)


def checksum(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def write_json(path, value):
    temporary = path.with_suffix('.new')
    temporary.write_text(json.dumps(value))
    temporary.replace(path)


def install(args):
    if os.geteuid() or socket.gethostname() != 'school-server':
        stop('Потрібна окрема VM з іменем хоста school-server.')
    if output('lsb_release', '-is') != 'Ubuntu' or output('lsb_release', '-rs') != '24.04':
        stop('Потрібна Ubuntu Server 24.04.')
    if not re.fullmatch(r'[a-z][a-z0-9._-]{0,19}', args.teacher):
        stop('Перевірте логін учителя.')
    if not re.fullmatch(r'[A-Z][A-Z0-9-]{0,14}', args.domain):
        stop('Перевірте коротке ім’я домену.')
    if len(args.realm) > 240 or len(args.realm.split('.')) < 2 or not all(
            re.fullmatch('[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?', part) for part in args.realm.split('.')):
        stop('Перевірте назву домену.')
    ip = ipaddress.IPv4Address(args.address)
    upstream = ipaddress.IPv4Address(args.dns)
    if ip == upstream or upstream.is_loopback or upstream.is_unspecified:
        stop('Укажіть доступний зовнішній для домену сервер DNS.')
    interfaces = json.loads(output('ip', '-j', '-4', 'address'))
    lan = next((i['ifname'] for i in interfaces if i['ifname'] != 'lo'
                and any(a['local'] == str(ip) for a in i['addr_info'])), None)
    if not lan:
        stop('VM не має вибраної IPv4-адреси.')
    site = dict(address=str(ip), dns_forwarder=str(upstream), domain=args.domain,
                realm=args.realm.upper(), lan_interface=lan)
    lock = open('/run/scm-setup.lock', 'w')
    fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    state_dir = Path('/var/lib/scm-setup')
    state_dir.mkdir(mode=0o700, exist_ok=True)
    record = state_dir / 'site.json'
    database = Path('/var/lib/samba/private/sam.ldb')
    if record.exists() and json.loads(record.read_text()) != site:
        stop('Збережені параметри VM відрізняються. Перевірте домен, адресу й DNS.')
    if database.exists():
        if (output('testparm', '-s', '--parameter-name=realm').upper() != site['realm']
                or output('testparm', '-s', '--parameter-name=workgroup').upper() != site['domain']
                or socket.getfqdn().lower() != 'school-server.' + args.realm):
            stop('Ця VM обслуговує інший домен.')
        if not record.exists() and not Path('/etc/scm-panel').is_dir():
            stop('На VM уже є інший контролер домену. Виберіть окрему VM.')
    if not record.exists():
        write_json(record, site)
    with tempfile.TemporaryDirectory(dir=state_dir) as staging:
        stage = Path(staging)
        archive = stage / 'release.tar.gz'
        shutil.copyfile(args.archive, archive)
        if checksum(archive) != args.digest:
            stop('Контрольна сума переданого архіву не збігається.')
        bundle = stage / 'bundle'
        bundle.mkdir()
        with tarfile.open(archive) as tar:
            tar.extractall(bundle, filter='data')
        if (bundle / 'architecture').read_text().strip() != output('dpkg', '--print-architecture'):
            stop('Архітектура комплекту відрізняється від архітектури VM.')
        subprocess.run(['sha256sum', '--quiet', '-c', 'SHA256SUMS'], cwd=bundle, check=True)
        version = (bundle / 'VERSION').read_text().strip()
        msi = f'ScmAgent-{version}-x64.msi'
        previous = Path('/var/lib/samba/sysvol') / args.realm / 'scripts/scm' / msi
        if previous.exists() and checksum(previous) != checksum(bundle / msi):
            stop('Сервер уже має іншу збірку MSI цієї версії. Використайте початковий комплект або новішу версію.')
        scripts = bundle / 'server'
        pending = state_dir / 'admin-password-pending'
        if not database.exists():
            run('bash', scripts / 'install-samba.sh')
            pending.touch()
            options = [v for k, val in site.items() for v in ('--' + k.replace('_', '-'), val)]
            run('python3', scripts / 'provision-samba.py', *options)
        run('systemctl', 'is-active', 'samba-ad-dc')
        if pending.exists():
            run('python3', scripts / 'set-admin-password.py')
            pending.unlink()
        installed = state_dir / 'panel-digest'
        if not installed.exists() or installed.read_text() != args.digest:
            run('bash', scripts / 'install-panel.sh')
            installed.write_text(args.digest)
        url = 'https://school-server.' + args.realm + ':8443'
        run('curl', '--noproxy', '*', '--fail', '--silent', '--show-error', '--max-time', '10',
            '--cacert', '/etc/scm-panel/lab-ca.crt', url + '/healthz')
        members = output('samba-tool', 'group', 'listmembers', 'vchyteli').lower().splitlines()
        if args.teacher not in members:
            teacher_pending = state_dir / ('teacher-' + args.teacher)
            exists = args.teacher in output('samba-tool', 'user', 'list').lower().splitlines()
            if exists and not teacher_pending.exists():
                stop('Цей логін уже зайнято. Виберіть новий логін учителя.')
            if not exists:
                teacher_pending.touch()
                print('\nВведіть пароль нового вчителя.', flush=True)
                run('samba-tool', 'user', 'create', args.teacher)
            run('samba-tool', 'group', 'addmembers', 'vchyteli', args.teacher)
            teacher_pending.unlink(missing_ok=True)
        print('\nПанель відповідає у віртуальній машині.', flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    for name in ('archive', 'digest', 'realm', 'domain', 'address', 'dns', 'teacher'):
        parser.add_argument(name)
    install(parser.parse_args())
