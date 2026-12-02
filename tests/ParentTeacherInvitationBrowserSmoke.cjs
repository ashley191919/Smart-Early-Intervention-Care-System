'use strict';

// Local HTTPS fixture. The browser lifecycle follows TeacherDraftBrowserSmoke.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const https = require('node:https');
const { spawn, execFileSync } = require('node:child_process');
const { createHash, X509Certificate } = require('node:crypto');

const root = path.resolve(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const edge = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const openssl = 'C:/Program Files/Git/usr/bin/openssl.exe';
const qrLibrary = path.join(os.homedir(), '.nuget/packages/qrcoder/1.8.0/lib/net40/QRCoder.dll');
const powershell = path.join(process.env.SystemRoot || 'C:/Windows', 'System32/WindowsPowerShell/v1.0/powershell.exe');
const id = n => String(n).padStart(8, '0') + '-0000-4000-8000-000000000001';
const caseId = id(1), task = id(2);
const tasks = [{ taskId: task, title: 'Synthetic questionnaire A', completed: false },
  { taskId: id(3), title: 'Synthetic questionnaire B', completed: false },
  { taskId: id(4), title: 'Synthetic completed questionnaire', completed: true }];
const token = 'synthetic-invitation-browser-session';
const invitePath = '/api/parent/cases/' + caseId + '/teacher-invitation';
const blockedPorts = new Set([3306, 33326, 33376, 33386, 5186, 5188]);
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

function pngFor(url) {
  // Both values are local test inputs. The URL never contains a real credential.
  const quote = value => "'" + value.replaceAll("'", "''") + "'";
  const code = [
    "$ErrorActionPreference='Stop'",
    'Add-Type -Path ' + quote(qrLibrary),
    '$qr=[QRCoder.QRCodeGenerator]::GenerateQrCode(' + quote(url) + ',[QRCoder.QRCodeGenerator+ECCLevel]::Q)',
    '$png=[QRCoder.PngByteQRCode]::new($qr)',
    '[Console]::Write([Convert]::ToBase64String($png.GetGraphic(6)))',
    '$png.Dispose()',
    '$qr.Dispose()'
  ].join('\n');
  const result = execFileSync(powershell, ['-NoProfile', '-NonInteractive', '-EncodedCommand',
    Buffer.from(code, 'utf16le').toString('base64')], { encoding: 'utf8', windowsHide: true, timeout: 10000 }).trim();
  assert.ok(Buffer.from(result, 'base64').subarray(0, 8).equals(Buffer.from('89504e470d0a1a0a', 'hex')));
  return 'data:image/png;base64,' + result;
}

function makeFixture(tls) {
  const state = { posts: [], status: 200, origin: '', invitation: null };
  const server = https.createServer(tls, async (req, res) => {
    const json = (value, status = 200) => {
      res.writeHead(status, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
      res.end(JSON.stringify(value));
    };
    try {
      const url = new URL(req.url, state.origin);
      if (url.origin !== state.origin || req.headers.host !== new URL(state.origin).host) return json({}, 400);
      const route = url.pathname;
      if (route.startsWith('/api/')) {
        if (req.headers.authorization !== 'Bearer ' + token) return json({}, 401);
        if (req.method === 'GET') {
          if (route === '/api/parent/cases') return json([{ caseId, childName: 'Synthetic child', caseCode: 'FIXTURE-1' }]);
          if (route === '/api/parent/profile' || route === '/api/parent/cases/' + caseId + '/tasks') return json([]);
          if (route === '/api/parent/consent/context') return json({
            document: { documentVersionId: id(5), scopeCode: 'CASE', title: 'Synthetic consent', version: '1',
              content: 'Fixture only', contentHash: 'a'.repeat(64) },
            targets: [{ caseId, consentId: id(6), dataUseDecision: 'AGREED', teacherParticipation: 'AGREED' }]
          });
          if (route === invitePath) return json({ teacherParticipation: 'AGREED', tasks });
        }
        if (route === invitePath && req.method === 'POST') {
          if (req.headers.origin !== state.origin) return json({}, 403);
          let body = '';
          for await (const chunk of req) {
            body += chunk;
            if (body.length > 4096) return json({}, 413);
          }
          const payload = JSON.parse(body);
          state.posts.push(payload);
          if (state.status !== 200) return json({ code: 'SYNTHETIC_REJECTION' }, state.status);
          return json(state.invitation);
        }
        return json({}, 404);
      }
      const file = path.resolve(root, '.' + decodeURIComponent(route));
      if (req.method !== 'GET' || !file.startsWith(root + path.sep) || !fs.statSync(file, { throwIfNoEntry: false })?.isFile()) {
        return json({}, 404);
      }
      const types = { '.html': 'text/html', '.css': 'text/css', '.js': 'text/javascript', '.svg': 'image/svg+xml' };
      res.writeHead(200, { 'Content-Type': (types[path.extname(file)] || 'application/octet-stream') + '; charset=utf-8' });
      res.end(fs.readFileSync(file));
    } catch {
      if (!res.headersSent) json({}, 500);
      else res.end();
    }
  });
  return { state, server };
}

class Cdp {
  constructor(socket) {
    this.socket = socket;
    this.next = 0;
    this.pending = new Map();
    this.blocked = [];
    this.errors = [];
    socket.addEventListener('message', event => {
      const message = JSON.parse(event.data);
      if (message.id) {
        const entry = this.pending.get(message.id);
        if (!entry) return;
        this.pending.delete(message.id);
        clearTimeout(entry.timer);
        if (message.error) entry.reject(Error(message.error.message));
        else entry.resolve(message.result);
      } else if (message.method === 'Runtime.exceptionThrown') {
        this.errors.push(message.params.exceptionDetails.text);
      } else if (message.method === 'Fetch.requestPaused') {
        const { request, requestId } = message.params;
        const allowed = request.url.startsWith(this.origin + '/');
        if (!allowed) this.blocked.push(new URL(request.url).origin);
        this.send(allowed ? 'Fetch.continueRequest' : 'Fetch.failRequest',
          allowed ? { requestId } : { requestId, errorReason: 'BlockedByClient' }).catch(error => this.errors.push(error.message));
      }
    });
  }

  send(method, params = {}) {
    return new Promise((resolve, reject) => {
      const id = ++this.next;
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(Error('Browser command timed out: ' + method));
      }, 4000);
      this.pending.set(id, { resolve, reject, timer });
      this.socket.send(JSON.stringify({ id, method, params }));
    });
  }

  async evaluate(expression) {
    const response = await this.send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    if (response.exceptionDetails) throw Error(response.exceptionDetails.text);
    return response.result.value;
  }

  async until(expression) {
    for (let i = 0; i < 100; i++) {
      if (await this.evaluate(expression)) return;
      await sleep(40);
    }
    throw Error('Expected UI did not appear: ' + expression);
  }

  async screenshot(directory, name) {
    const { data } = await this.send('Page.captureScreenshot', { format: 'png' });
    fs.writeFileSync(path.join(directory, name + '.png'), Buffer.from(data, 'base64'));
  }
}

function gitPreflight() {
  const expectedRoot = 'C:/Users/Rache/source/repos/ashley191919/Smart-Early-Intervention-Care-System-three-way-integration-v2';
  const normalize = value => path.resolve(value).replaceAll(path.sep, '/').toLowerCase();
  const cwd = path.dirname(path.dirname(root));
  assert.equal(normalize(cwd), normalize(expectedRoot), 'Unexpected script worktree');
  assert.equal(normalize(process.cwd()), normalize(expectedRoot), 'Run from the designated v2 worktree');

  const gitEnv = { ...process.env };
  const count = gitEnv.GIT_CONFIG_COUNT ?? '0';
  assert.match(count, /^(0|[1-9][0-9]*)$/, 'Invalid inherited Git config count');
  const index = Number(count);
  assert.ok(Number.isSafeInteger(index) && index < Number.MAX_SAFE_INTEGER, 'Invalid inherited Git config size');
  const key = 'GIT_CONFIG_KEY_' + index;
  const value = 'GIT_CONFIG_VALUE_' + index;
  assert.ok(!Object.keys(gitEnv).some(name => [key, value].includes(name.toUpperCase())),
    'Git config append slot is occupied');
  gitEnv.GIT_CONFIG_COUNT = String(index + 1);
  gitEnv[key] = 'safe.directory';
  gitEnv[value] = expectedRoot;

  const git = (...args) => {
    try {
      return execFileSync('git', ['--no-optional-locks', ...args], {
        cwd, env: gitEnv, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe']
      }).trimEnd();
    } catch {
      throw Error('Git preflight failed: git ' + args.join(' '));
    }
  };
  assert.equal(normalize(git('rev-parse', '--show-toplevel')), normalize(expectedRoot));
  assert.equal(git('branch', '--show-current'), 'codex/16-three-way-integration-v2');
  assert.equal(git('rev-parse', 'HEAD'), 'fa92c135b2f40a832bd71bea497ef46b027831d6');
  const expectedStatus = [
    ' M EarlyInterventionCare.Api/wwwroot/parent-mvp-workspace.html',
    ' M EarlyInterventionCare.Api/wwwroot/parent-mvp/js/parent-account-workspace.js',
    ' M tests/StructuredFormsLiveBrowser.cjs',
    '?? tests/ParentTeacherInvitationBrowserSmoke.cjs'
  ];
  const status = git('status', '--porcelain=v1', '--untracked-files=all').replaceAll('\r\n', '\n');
  assert.ok(status === expectedStatus.join('\n'), 'Unexpected v2 worktree status');
  console.log('PASS Git preflight: v2 branch, checkpoint and four expected changes');
}

async function run() {
  gitPreflight();
  for (const file of [edge, openssl, qrLibrary, powershell]) assert.ok(fs.existsSync(file), 'Missing local dependency: ' + file);
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'earlycare-parent-invitation-browser-'));
  console.log('EVIDENCE ' + directory);
  const certificate = path.join(directory, 'fixture.pem'), privateKey = path.join(directory, 'fixture-key.pem');
  let tls;
  try {
    execFileSync(openssl, ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1', '-subj', '/CN=127.0.0.1',
      '-addext', 'subjectAltName=IP:127.0.0.1', '-keyout', privateKey, '-out', certificate],
    { windowsHide: true, stdio: 'ignore', timeout: 10000 });
    tls = { cert: fs.readFileSync(certificate), key: fs.readFileSync(privateKey) };
  } finally {
    for (const file of [certificate, privateKey]) if (fs.existsSync(file)) fs.unlinkSync(file);
  }
  const spki = new X509Certificate(tls.cert).publicKey.export({ type: 'spki', format: 'der' });
  const pin = createHash('sha256').update(spki).digest('base64');
  const { state, server } = makeFixture(tls);
  let browser, socket, cdp, stage = 'fixture startup';
  try {
    await new Promise((resolve, reject) => {
      server.once('error', reject);
      server.listen(0, '127.0.0.1', resolve);
    });
    const port = server.address().port;
    assert.ok(!blockedPorts.has(port));
    state.origin = 'https://127.0.0.1:' + port;
    console.log('FIXTURE PID ' + process.pid + ' PORT ' + port);
    const invitationUrl = state.origin + '/?role=teacher#code=SYNTHETIC';
    state.invitation = { invitationUrl, qrCodeDataUrl: pngFor(invitationUrl), authorizationCode: 'SYNTHETIC' };
    stage = 'Edge startup';
    const profile = path.join(directory, 'profile'), devtools = path.join(profile, 'DevToolsActivePort');
    browser = spawn(edge, ['--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-background-networking',
      '--disable-sync', '--disable-extensions', '--no-proxy-server',
      '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
      '--ignore-certificate-errors-spki-list=' + pin, '--remote-debugging-port=0',
      '--remote-debugging-address=127.0.0.1', '--user-data-dir=' + profile, 'about:blank'], { windowsHide: true, stdio: 'ignore' });
    let launchError;
    browser.once('error', error => { launchError = error; });
    console.log('EDGE PID ' + browser.pid);
    for (let i = 0; i < 160 && !fs.existsSync(devtools); i++) {
      if (launchError || browser.exitCode !== null) throw launchError || Error('Edge exited before DevTools startup');
      await sleep(50);
    }
    const debugPort = Number(fs.readFileSync(devtools, 'utf8').split('\n')[0]);
    assert.ok(Number.isInteger(debugPort) && debugPort > 1024 && debugPort < 65536 && !blockedPorts.has(debugPort));
    console.log('DEVTOOLS PORT ' + debugPort);
    const debugOrigin = 'http://127.0.0.1:' + debugPort;
    const target = await (await fetch(debugOrigin + '/json/new?about:blank', { method: 'PUT', redirect: 'error', signal: AbortSignal.timeout(4000) })).json();
    assert.equal(new URL(target.webSocketDebuggerUrl).origin, 'ws://127.0.0.1:' + debugPort);
    socket = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(Error('DevTools WebSocket timed out')), 4000);
      socket.addEventListener('open', () => { clearTimeout(timer); resolve(); }, { once: true });
      socket.addEventListener('error', () => { clearTimeout(timer); reject(Error('DevTools WebSocket failed')); }, { once: true });
    });
    cdp = new Cdp(socket);
    cdp.origin = state.origin;
    await cdp.send('Page.enable');
    await cdp.send('Runtime.enable');
    await cdp.send('Fetch.enable');
    await cdp.send('Page.addScriptToEvaluateOnNewDocument', { source: 'if(location.origin===' + JSON.stringify(state.origin) +
      ')sessionStorage.setItem("earlycare.parent.mvp.accessToken",' + JSON.stringify(token) + ')' });
    const click = selector => cdp.evaluate('document.querySelector(' + JSON.stringify(selector) + ').click()');
    const opened = '!!document.querySelector("#teacher-invite-form")';
    const selected = '#teacher-invite-form [name=taskId]';
    const submit = '#teacher-invite-form [type=submit]';
    const edit = '[data-invite-edit]';
    const confirm = '[data-invite-confirmation]';
    const alert = '#teacher-invite-form [role=alert]:not([hidden])';
    const confirmScope = async () => {
      await click(submit);
      await cdp.until('!!document.querySelector("' + confirm + ':not([hidden])")');
      assert.deepEqual(await cdp.evaluate('Array.from(document.querySelectorAll("' + confirm + ' li"), e=>e.textContent)'), [tasks[0].title]);
    };
    const layout = async (width, height, name) => {
      await cdp.send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
      await cdp.evaluate('new Promise(requestAnimationFrame)');
      assert.deepEqual(await cdp.evaluate('(()=>{const dialog=document.querySelector("#modal"),r=dialog.getBoundingClientRect();return [innerWidth,innerHeight,document.documentElement.scrollWidth<=innerWidth,dialog.scrollWidth<=dialog.clientWidth,r.left>=-1&&r.right<=innerWidth+1&&r.top>=-1&&r.bottom<=innerHeight+1]})()'),
        [width, height, true, true, true]);
      await cdp.screenshot(directory, name + '-' + width);
    };
    stage = 'selection and cancellation';
    await cdp.send('Page.navigate', { url: state.origin + '/parent-mvp-workspace.html' });
    await cdp.until('!!document.querySelector("[data-action=teacher-invite]")');
    await click('[data-action=teacher-invite]');
    await cdp.until(opened);
    assert.deepEqual(await cdp.evaluate('Array.from(document.querySelectorAll("' + selected + '"),e=>[e.checked,e.disabled])'),
      [[false,false], [false,false], [false,true]]);
    await layout(1440, 900, 'selection');
    await layout(390, 844, 'selection');
    await click(submit);
    await cdp.until('!!document.querySelector("' + alert + '")');
    assert.equal(state.posts.length, 0);
    await click(selected);
    await confirmScope();
    await click(edit);
    assert.equal(state.posts.length, 0);
    assert.equal(await cdp.evaluate('document.querySelector("' + confirm + '").hidden'), true);
    console.log('PASS empty and cancelled selections issued zero POSTs; completed option disabled');
    for (const [status, message] of [[403, '目前沒有存取權限。'], [404, '找不到資料，或目前已無法存取。'], [409, '暫時無法完成操作，請重新確認。']]) {
      stage = 'API ' + status;
      state.status = status;
      await confirmScope();
      const count = state.posts.length;
      await click(submit);
      await cdp.until('document.querySelector(' + JSON.stringify(alert) + ')?.textContent===' + JSON.stringify(message));
      assert.equal(state.posts.length, count + 1);
      assert.deepEqual(state.posts.at(-1), { taskIds: [task] });
      assert.equal(await cdp.evaluate('!!document.querySelector("#parent-teacher-code")'), false);
      console.log('PASS HTTP ' + status + ' rejected without revealing an invitation');
    }
    stage = 'successful invitation';
    state.status = 200;
    await confirmScope();
    await click(submit);
    await cdp.until('!!document.querySelector("#parent-teacher-code") && document.querySelector("#modal-body img").naturalWidth>0');
    assert.equal(state.posts.length, 4);
    assert.deepEqual(state.posts.at(-1), { taskIds: [task] });
    assert.equal(await cdp.evaluate('document.querySelector("#modal-body a[target=_blank]").href'), invitationUrl);
    assert.equal(await cdp.evaluate('document.querySelector("#modal-body img").src'), state.invitation.qrCodeDataUrl);
    await layout(390, 844, 'invitation');
    await layout(1440, 900, 'invitation');
    assert.deepEqual(cdp.errors, []);
    console.log('PASS exact taskIds, same-origin link, PNG and two viewport sizes');
    stage = 'QR decoding';
    const decoded = await cdp.evaluate('(async()=>{if(!globalThis.BarcodeDetector||(await BarcodeDetector.getSupportedFormats()).indexOf("qr_code")<0)return null;const bitmap=await createImageBitmap(document.querySelector("#modal-body img"));try{return (await new BarcodeDetector({formats:["qr_code"]}).detect(bitmap)).map(result=>result.rawValue);}finally{bitmap.close();}})()');
    if (decoded === null) throw Error('BLOCKED: this Edge build does not expose QR decoding through BarcodeDetector');
    assert.deepEqual(decoded, [invitationUrl]);
    console.log('PASS QR decodes to the displayed invitation URL');
  } catch (error) {
    console.error('Stage: ' + stage);
    if (cdp && socket.readyState === WebSocket.OPEN) {
      try { await cdp.screenshot(directory, 'failure'); } catch {}
    }
    throw error;
  } finally {
    if (cdp && socket.readyState === WebSocket.OPEN) {
      try { await cdp.send('Browser.close'); } catch {}
    }
    socket?.close();
    if (server.listening) {
      await new Promise(resolve => {
        server.close(resolve);
        server.closeAllConnections();
      });
      console.log('FIXTURE CLOSED');
    }
    if (browser?.pid) {
      for (let i = 0; i < 30 && browser.exitCode === null && browser.signalCode === null; i++) await sleep(100);
      if (browser.exitCode === null && browser.signalCode === null) {
        console.error('EDGE REMAINING PID ' + browser.pid);
        browser.unref();
        process.exitCode = 1;
      } else console.log('EDGE EXIT');
    }
  }
}

if (process.argv[2] === '--git-preflight' && process.argv.length === 3) {
  gitPreflight();
} else if (process.argv[2] === '--qr-fixture-check' && process.argv.length === 3) {
  pngFor('https://127.0.0.1:49152/?role=teacher#code=SYNTHETIC');
  console.log('PASS offline fixture QR PNG generation');
} else if (process.argv[2] === '--isolated-browser' && process.argv.length === 3) {
  run().catch(error => { console.error(error.message); process.exitCode = 1; });
} else {
  console.error('Specify --git-preflight, --isolated-browser or --qr-fixture-check');
  process.exitCode = 1;
}
