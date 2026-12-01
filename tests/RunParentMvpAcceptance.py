"""Own disposable MySQL process + real parent API/browser acceptance. Never uses Staging.

Requires Python, .NET 8, Node 22+, MySQL 8.0 and Edge on Windows.
Run: python tests/RunParentMvpAcceptance.py --browser
All data/logs remain in a new TEMP directory, outside Git. No credentials are printed.
"""
import argparse
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import tempfile
import time

parser = argparse.ArgumentParser()
parser.add_argument('--mysql-bin', default='C:/Program Files/MySQL/MySQL Server 8.0/bin')
parser.add_argument('--browser', action='store_true')
parser.add_argument('--interactive', action='store_true', help='Keep the isolated HTTPS fixture running for manual testing; Ctrl+C stops only its own processes.')
parser.add_argument('--smtp-recipient', help='Explicit approved real recipient; only with --interactive. SMTP settings are read from existing local User Secrets.')
parser.add_argument('--forms', action='store_true', help='Install supplied form snapshots into a fresh synthetic manual database only.')
parser.add_argument('--mysql-port', type=int, choices=[33376,33377,33378], default=33376)
parser.add_argument('--https-port', type=int, choices=[5395,5396,5397], default=5395)
args = parser.parse_args()
if args.forms and not (args.interactive or args.browser):
    parser.error('--forms requires --interactive or --browser')
if args.smtp_recipient and (not args.interactive or args.browser):
    parser.error('--smtp-recipient requires --interactive without --browser')
repo = Path(__file__).resolve().parent.parent
binary = Path(args.mysql_bin)
root = Path(tempfile.mkdtemp(prefix='earlycare-parent-acceptance-'))
flags = subprocess.CREATE_NO_WINDOW if os.name == 'nt' else 0
process = host = None
handles = []

def run(command, **kwargs):
    return subprocess.run(command, check=True, cwd=repo, creationflags=flags, **kwargs)

def free_port(port):
    with socket.socket() as probe:
        probe.bind(('127.0.0.1', port))

def sql(text):
    run([str(binary/'mysql.exe'), '--no-defaults', '--protocol=TCP', '--host=127.0.0.1',
         '--port='+str(args.mysql_port), '--user=root', '--batch'], input=text, text=True, capture_output=True)

def logged(command, label, env=None):
    result = run(command, env=env, capture_output=True, text=True, encoding='utf-8', errors='replace')
    (root/(label+'.log')).write_text(result.stdout+result.stderr, encoding='utf-8')
    print(result.stdout.strip())

try:
    free_port(args.mysql_port)
    if args.browser or args.interactive:
        free_port(args.https_port)
    with (root/'initialize.log').open('w') as log:
        run([str(binary/'mysqld.exe'), '--no-defaults', '--initialize-insecure',
             '--basedir='+str(binary.parent), '--datadir='+str(root/'data'), '--console'], stdout=log, stderr=log)
    mysql_log = (root/'mysql.log').open('w'); handles.append(mysql_log)
    process = subprocess.Popen([str(binary/'mysqld.exe'), '--no-defaults',
        '--basedir='+str(binary.parent), '--datadir='+str(root/'data'),
        '--bind-address=127.0.0.1', '--port='+str(args.mysql_port), '--mysqlx=OFF', '--skip-log-bin',
        '--innodb-buffer-pool-size=64M', '--console'], stdout=mysql_log, stderr=mysql_log, creationflags=flags)
    for attempt in range(100):
        if process.poll() is not None:
            raise RuntimeError('Dedicated MySQL exited; see TEMP logs.')
        try:
            sql('SELECT 1;'); break
        except subprocess.CalledProcessError:
            time.sleep(.2)
    else:
        raise RuntimeError('Dedicated MySQL readiness timed out.')
    password = secrets.token_hex(32)
    sql(''.join(f"CREATE USER 'parent_acceptance_app'@'{h}' IDENTIFIED BY '{password}';" for h in ['localhost','127.0.0.1']))
    build = root/'build'
    logged(['dotnet','build','tests/ParentMvpAcceptance/ParentMvpAcceptance.csproj','-c','Release',
            '--artifacts-path',str(build),'--nologo','-v','q'], 'build')
    dll = str(build/'bin/ParentMvpAcceptance/release/ParentMvpAcceptance.dll')

    def fixture(name):
        db = 'earlycare_parent_acceptance_'+name
        sql(f'CREATE DATABASE `{db}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;'+
            ''.join(f"GRANT ALL PRIVILEGES ON `{db}`.* TO 'parent_acceptance_app'@'{h}';" for h in ['localhost','127.0.0.1']))
        env = os.environ.copy()
        env['EARLYCARE_PARENT_ACCEPTANCE_CONNECTION'] = f'Server=127.0.0.1;Port={args.mysql_port};Database={db};User ID=parent_acceptance_app;Password={password};SslMode=Disabled;AllowPublicKeyRetrieval=True;DateTimeKind=Utc;'
        env['EARLYCARE_PARENT_ACCEPTANCE_MYSQL_PORT'] = str(args.mysql_port)
        env['EARLYCARE_PARENT_ACCEPTANCE_HTTPS_PORT'] = str(args.https_port)
        env['EARLYCARE_PARENT_ACCEPTANCE_MANIFEST'] = str(root/(name+'-ids.json'))
        env['EARLYCARE_PARENT_ACCEPTANCE_RESULT'] = str(root/(name+'-results.json'))
        return env

    env = fixture('api')
    logged(['dotnet',dll], 'api', env)
    env['EARLYCARE_PARENT_ACCEPTANCE_RESULT'] = str(root/'api-restart-results.json')
    logged(['dotnet',dll,'--verify-persistence'], 'api-restart', env)
    if args.forms:
        forms_env = fixture('forms')
        logged(['dotnet',dll,'--forms','--structured-checks'], 'structured-api', forms_env)
        logged(['dotnet',dll,'--verify-forms-persistence'], 'structured-restart', forms_env)
    if args.browser or args.interactive:
        env = fixture('manual' if args.interactive else 'browser')
        if args.interactive:
            env['EARLYCARE_PARENT_ACCEPTANCE_USE_LOCAL_CERT'] = '1'
            if args.smtp_recipient:
                env['EARLYCARE_PARENT_ACCEPTANCE_SMTP_EMAIL'] = args.smtp_recipient
        host_log = (root/'host.log').open('w'); handles.append(host_log)
        host = subprocess.Popen(['dotnet',dll,'--serve']+(['--forms'] if args.forms else []),cwd=repo,env=env,stdout=host_log,stderr=host_log,creationflags=flags)
        for attempt in range(100):
            if host.poll() is not None:
                raise RuntimeError('Synthetic HTTPS fixture exited.')
            ready = subprocess.run(['curl.exe','-k','--silent','--fail',f'https://127.0.0.1:{args.https_port}/_acceptance/ids'],capture_output=True,creationflags=flags)
            if ready.returncode == 0:
                break
            time.sleep(.2)
        else:
            raise RuntimeError('Synthetic HTTPS fixture readiness timed out.')
        if args.interactive:
            print(f'Manual parent test: https://localhost:{args.https_port}/?role=parent', flush=True)
            print('Approved SMTP account: '+args.smtp_recipient+'; no mailbox route; invitation /_acceptance/invitation' if args.smtp_recipient else 'Synthetic account: parent@example.invalid; mailbox /_acceptance/mailbox; invitation /_acceptance/invitation', flush=True)
            print('Separate synthetic database, no shared Staging. '+('Real mail only after user request. ' if args.smtp_recipient else 'No real mail. ')+'Ctrl+C closes this fixture. Evidence: '+str(root), flush=True)
            while host.poll() is None:
                time.sleep(1)
        else:
            env['EARLYCARE_PARENT_BROWSER_EVIDENCE'] = str(root/'screenshots')
            env['EARLYCARE_FORMS_BROWSER_BASE'] = f'https://127.0.0.1:{args.https_port}'
            logged(['node','tests/StructuredFormsLiveBrowser.cjs' if args.forms else 'tests/ParentMvpBrowserAcceptance.cjs'], 'browser', env)
            host.terminate(); host.wait(timeout=15); host = None
            logged(['dotnet',dll,'--verify-forms-persistence' if args.forms else '--verify-persistence'], 'browser-restart', env)
    print('Evidence:',root)
except KeyboardInterrupt:
    print('Stopped manual synthetic fixture.', flush=True)
except subprocess.CalledProcessError as error:
    # Do not print connection environment or SQL input containing the generated password.
    (root/'failed-command.log').write_text(str(error.stdout or '')+str(error.stderr or ''), encoding='utf-8')
    print('FAIL; inspect dedicated TEMP evidence:',root)
    raise SystemExit(1)
finally:
    if host is not None and host.poll() is None:
        host.terminate(); host.wait(timeout=15)
    if process is not None and process.poll() is None:
        # Port was checked free before starting our own process with a new datadir.
        subprocess.run([str(binary/'mysqladmin.exe'),'--no-defaults','--protocol=TCP',
            '--host=127.0.0.1','--port='+str(args.mysql_port),'--user=root','shutdown'],capture_output=True,creationflags=flags)
        try:
            process.wait(timeout=15)
        except subprocess.TimeoutExpired:
            process.terminate(); process.wait(timeout=15)
    for handle in handles:
        handle.close()
