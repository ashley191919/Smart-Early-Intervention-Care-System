"""Local handoff integrity check. Reads candidate files only; never reads secrets/config outside Git scope.
Default is read-only. --write-manifest updates the local manifest, not Git. --self-test uses TEMP only.
"""
import argparse
import hashlib
import json
import re
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = 'docs/parent-local-delivery-manifest-20261129.json'
ALLOWED = {'.cs', '.csproj', '.js', '.cjs', '.css', '.html', '.md', '.json', '.py'}
FORBIDDEN = {'bin', 'obj', '.vs', 'node_modules', '.git', '__pycache__'}
PATTERNS = {
    'private-key': re.compile(r'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----'),
    'literal-jwt': re.compile(r'eyJ[A-Za-z0-9_-]{15,}\.[A-Za-z0-9_-]{15,}\.[A-Za-z0-9_-]{15,}'),
    'credential-uri': re.compile(r'(?i)(?:mysql|smtp|https?)://[^\s/:]+:[^\s/@]+@'),
    'literal-password': re.compile(r'(?i)(?:password|smtpPassword|appPassword)\s*[=:]\s*["\x27]([^"\x27\r\n]{8,})["\x27]'),
}

def git(*args):
    return subprocess.check_output(['git', *args], cwd=ROOT, stderr=subprocess.DEVNULL).decode('utf-8')

def candidates(base):
    rows = git('diff', '--name-only', '-z', base).split('\0') + git('ls-files', '--others', '--exclude-standard', '-z').split('\0')
    return sorted(set(name for name in rows if name and name != MANIFEST))

def read_candidate(root, name):
    relative = Path(name)
    if relative.is_absolute() or '..' in relative.parts or any(':' in p for p in relative.parts):
        raise ValueError('path outside handoff scope')
    file = root / relative
    resolved = file.resolve()
    if not resolved.is_relative_to(root.resolve()) or file.is_symlink():
        raise ValueError('symlink or resolved path outside workspace')
    if any(part.lower() in FORBIDDEN for part in relative.parts):
        raise ValueError('generated/private directory')
    if relative.suffix.lower() not in ALLOWED:
        raise ValueError('unexpected binary/credential/artifact extension')
    if 'Migrations' in relative.parts or 'ModelSnapshot' in relative.name:
        raise ValueError('formal migration/snapshot not authorized for this handoff')
    raw = file.read_bytes()
    if b'\x00' in raw:
        raise ValueError('binary content')
    text = raw.decode('utf-8-sig').replace('\r\n', '\n')
    return text, hashlib.sha256(text.encode('utf-8')).hexdigest().upper()

def findings(text):
    issues = []
    for number, line in enumerate(text.splitlines(), 1):
        for kind, pattern in PATTERNS.items():
            if pattern.search(line):
                issues.append({'kind': kind, 'line': number})
        for domain in re.findall(r'[A-Za-z0-9._%+-]+@([A-Za-z0-9.-]+\.[A-Za-z]{2,})', line):
            lower = domain.lower()
            if lower not in {'example.com', 'example.net', 'example.org'} and not lower.endswith(('.invalid', '.test', '.local')):
                issues.append({'kind': 'non-reserved-email-domain', 'line': number})
    return issues

def group(name):
    if name == 'tests/verify_parent_delivery.py': return 'delivery-verification'
    if name.startswith('docs/'): return 'contracts-evidence-and-runbook'
    if name.startswith('tests/'): return 'isolated-regression-and-fixture'
    if '/ParentModule/' in name: return 'consent-access-and-adapter'
    if '/Services/Questionnaires/' in name: return 'fixed-shared-contract-imports'
    if '/wwwroot/' in name: return 'parent-ui-and-client'
    return 'case-guardian-runtime-contracts'

def verify(root, expected, actual):
    failures = []
    by_path = {row['path']: row for row in expected}
    if len(by_path) != len(expected): failures.append({'kind': 'duplicate-manifest-path'})
    for name in sorted(set(actual) - set(by_path)): failures.append({'kind': 'unlisted-change', 'path': name})
    for name, row in by_path.items():
        try:
            text, digest = read_candidate(root, name)
            if digest != row['sha256']: failures.append({'kind': 'content-changed', 'path': name})
            for issue in findings(text): failures.append({'path': name, **issue})
        except (ValueError, OSError, UnicodeError) as error:
            failures.append({'kind': type(error).__name__, 'path': name})
    return failures

def self_test():
    count = 0
    with tempfile.TemporaryDirectory(prefix='earlycare-handoff-check-') as directory:
        root = Path(directory).resolve()
        assert root.parent == Path(tempfile.gettempdir()).resolve() and root.name.startswith('earlycare-handoff-check-')
        file = root / 'sample.js'; file.write_text('const sample = 1;\n', encoding='utf-8')
        _, digest = read_candidate(root, 'sample.js'); entries = [{'path': 'sample.js', 'sha256': digest}]
        assert not verify(root, entries, ['sample.js']); count += 1
        file.write_bytes(b'\xef\xbb\xbfconst sample = 1;\r\n')
        assert not verify(root, entries, ['sample.js']); count += 1
        file.write_text('const sample = 2;\n', encoding='utf-8')
        assert any(f['kind'] == 'content-changed' for f in verify(root, entries, ['sample.js'])); count += 1
        assert any(f['kind'] == 'unlisted-change' for f in verify(root, entries, ['sample.js', 'new.js'])); count += 1
        assert verify(root, [{'path': 'missing.js', 'sha256': digest}], []); count += 1
        assert findings('eyJ' + 'A' * 20 + '.' + 'B' * 20 + '.' + 'C' * 20); count += 1
        assert findings('pass' + 'word=' + chr(34) + 'synthetic-sensitive' + chr(34)); count += 1
        assert findings('name@' + 'gmail.com'); count += 1
        assert not findings('name@example.invalid'); count += 1
        file.write_bytes(b'\0binary')
        assert verify(root, entries, ['sample.js']); count += 1
        assert verify(root, [{'path': '../outside.js', 'sha256': digest}], []); count += 1
    print(json.dumps({'selfTests': count, 'result': 'PASS'}))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write-manifest', action='store_true')
    parser.add_argument('--self-test', action='store_true')
    args = parser.parse_args()
    if args.self_test:
        self_test(); return 0
    if not args.write_manifest and not (ROOT / MANIFEST).is_file():
        print(json.dumps({'result': 'BLOCKED', 'findings': [{'kind': 'manifest-missing'}]})); return 1
    prior = json.loads((ROOT / MANIFEST).read_text(encoding='utf-8')) if (ROOT / MANIFEST).is_file() else {}
    base = prior.get('baseHead', git('rev-parse', 'HEAD').strip())
    ancestor = subprocess.run(['git', 'merge-base', '--is-ancestor', base, 'HEAD'], cwd=ROOT,
                              stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    if ancestor.returncode != 0:
        print(json.dumps({'result': 'BLOCKED', 'findings': [{'kind': 'base-not-in-history'}]})); return 1
    actual = candidates(base)
    if args.write_manifest:
        entries = []
        for name in actual:
            text, digest = read_candidate(ROOT, name)
            if findings(text):
                print(json.dumps({'result': 'BLOCKED', 'path': name, 'findings': findings(text)})); return 1
            entries.append({'path': name, 'sha256': digest, 'group': group(name)})
        document = {'format': 'parent-local-delivery/v1', 'date': '2026-11-29', 'baseHead': base,
            'branch': git('branch', '--show-current').strip(), 'state': 'VERSIONED_INTEGRATION_CANDIDATE',
            'hashAlgorithm': 'SHA-256 of UTF-8 without BOM and with LF line endings',
            'excludedSelf': MANIFEST, 'files': entries}
        (ROOT / MANIFEST).write_text(json.dumps(document, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    if not (ROOT / MANIFEST).is_file():
        print(json.dumps({'result': 'BLOCKED', 'findings': [{'kind': 'manifest-missing'}]})); return 1
    document = json.loads((ROOT / MANIFEST).read_text(encoding='utf-8'))
    failures = verify(ROOT, document['files'], actual)
    if git('branch', '--show-current').strip() != document['branch']: failures.append({'kind': 'branch-changed'})
    print(json.dumps({'result': 'PASS' if not failures else 'BLOCKED', 'candidateFiles': len(document['files']),
        'baseHead': document['baseHead'], 'verifiedHead': git('rev-parse', 'HEAD').strip(),
        'workingTreeClean': not bool(git('status', '--porcelain').strip()), 'state': document['state'], 'findings': failures}, ensure_ascii=False, indent=2))
    return 1 if failures else 0

if __name__ == '__main__':
    sys.exit(main())
