'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { createPhase1Server } = require('./MedicalPhase1PreviewServer.cjs');
const { form, actor } = require('./MedicalCaseCreateFixtures.cjs');
const api = require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');
const draft = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js');
const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/js');
async function withClient(options, run) {
  const fixture = createPhase1Server(options);
  await new Promise(resolve => fixture.server.listen(0, '127.0.0.1', resolve));
  const origin = 'http://127.0.0.1:' + fixture.server.address().port;
  const events = {}, redirects = [];
  const context = { Headers, URL, AbortController, DOMException, setTimeout, clearTimeout,
    CustomEvent: class { constructor(type) { this.type = type; } },
    document: { querySelectorAll: () => [], querySelector: () => null,
      dispatchEvent: event => events[event.type]?.() },
    window: { addEventListener() {}, location: { origin: 'https://phase1.invalid', search: '?source=api', replace: href => redirects.push(href) } },
    fetch: (url, options) => fetch(origin + url, options) };
  for (const name of ['medical-api.js', 'staff-auth.js']) vm.runInNewContext(fs.readFileSync(path.join(root, name), 'utf8'), context);
  // Explicitly await a current Session rather than rely on concurrent startup timing.
  await context.window.StaffAuth.requireStaffSession();
  const client = draft.createPreparationClient({ source: 'api', origin: 'https://phase1.invalid',
    cookieFetch: context.window.StaffAuth.cookieFetch, adapter: draft.createContractAdapter() });
  const flow = draft.createSubmission({ client, getSession: context.window.StaffAuth.getCurrentUser,
    canCreate: user => user?.role === 'CASE_MANAGER', navigate: href => redirects.push(href), today: () => '2026-11-30' });
  try { await run({ ...fixture, context, client, flow, redirects }); }
  finally { fixture.server.closeAllConnections(); await new Promise(resolve => fixture.server.close(resolve)); }
}
for (const contactMode of ['new', 'existing']) test('shared 36a2207 Mock: Cookie client / CSRF / ' + contactMode + ' create / fresh reads', async () => {
  await withClient({}, async ({ client, flow, calls, redirects }) => {
    const page1 = await client.guardians(), page2 = await client.guardians(2);
    assert.equal(page1.length, 20); assert.equal(page2.length, 3);
    const result = await flow.submit({ ...form, contactMode, ...(contactMode === 'existing' ? {
      existingPrimaryContact: { guardianId: page2[0].guardianId, revision: page2[0].revision, relationship: 'caregiver' }
    } : { relationship: 'guardian' }) });
    assert.equal(result.ok, true); assert.deepEqual(redirects, [draft.detailHref(result.caseId)]);
    const detail = await client.detail(result.caseId), rows = await client.list();
    assert.equal(detail.contactRevision, contactMode === 'existing' ? 7 : 0);
    assert.equal(detail.address, '未提供'); assert.equal(detail.phone, '0912***000');
    assert.equal(rows.some(row => row.caseId === result.caseId), true);
    const postIndex = calls.findIndex(call => call.method === 'POST');
    assert.equal(calls[postIndex - 1].path, '/api/auth/csrf');
    assert.equal(calls[postIndex].headers['x-earlycare-csrf'], 'synthetic-phase1-csrf');
    assert.equal(calls.every(call => !call.headers.authorization), true);
  });
});
for (const status of [400,401,403,404,409,503]) test('shared Mock: HTTP ' + status + ' does not navigate or retry', async () => {
  await withClient({ status }, async ({ flow, calls, redirects }) => {
    const result = await flow.submit(form);
    assert.equal(result.ok, false); assert.equal(result.status, status);
    assert.equal(redirects.some(href => href.includes('case-detail')), false);
    if (status === 503) {
      assert.equal(result.outcomeUnknown, true);
      assert.equal((await flow.submit(form)).code, 'DUPLICATE_SUBMISSION');
    }
    assert.equal(calls.filter(call => call.method === 'POST').length, 1);
  });
});
for (const directoryStatus of [401,403,404,409,503]) test('shared Mock: Guardian ' + directoryStatus + ' never falls back', async () => {
  await withClient({ directoryStatus }, async ({ client, calls }) => {
    await assert.rejects(client.guardians(), error => error.status === directoryStatus);
    assert.equal(calls.filter(call => call.path.startsWith('/api/guardians')).length, 1);
    assert.equal(calls.some(call => call.path.includes('demo')), false);
  });
});
test('shared Mock: MEDICAL_STAFF cannot create', async () => {
  await withClient({ role: 'MEDICAL_STAFF' }, async ({ flow, calls }) => {
    assert.equal((await flow.submit(form)).status, 403);
    assert.equal(calls.some(call => call.method === 'POST'), false);
  });
});
test('API page bootstraps only on HTTPS API mode and rechecks trusted Session for actions', async () => {
  for (const mode of ['demo', 'api', 'invalid', 'http']) {
    const button = { disabled: true }, controls = [{ disabled: false }, button], feedback = { hidden: true, classList: { add() {} } };
    const listeners = {}, scripts = []; let current = null, posts = 0;
    const document = { querySelector: () => null, getElementById: id => id === 'case-create-form' ? { querySelectorAll: () => controls } : id === 'create-case-submit' ? button : feedback,
      addEventListener: (type, handler) => { listeners[type] = handler; }, dispatchEvent() {},
      createElement: () => ({}), head: { append: script => scripts.push(script) } };
    const window = { MedicalCaseMode: { mode: mode === 'demo' ? 'demo' : 'api', invalid: mode === 'invalid' },
      MedicalApi: api, MedicalCaseCreateDraft: draft, StaffAuth: { getCurrentUser: () => current,
        requireStaffSession: async () => current, cookieFetch: async () => { posts++; throw Error('unexpected'); } } };
    vm.runInNewContext(fs.readFileSync(path.join(root, 'medical-case-create-api.js'), 'utf8'), {
      document, window, CustomEvent: class {}, location: { origin: mode === 'http' ? 'http://fixture.invalid' : 'https://fixture.invalid', assign() {} }
    });
    if (mode === 'demo') { assert.equal(scripts.length, 0); assert.equal(window.MedicalCaseCreateApi, undefined); continue; }
    if (mode === 'http') { assert.equal(button.disabled, true); assert.equal(window.MedicalCaseCreateApi, undefined); continue; }
    assert.equal(button.disabled, true);
    current = { ...actor, role: 'MEDICAL_STAFF' }; listeners['staff-authenticated']();
    assert.equal(button.disabled, true);
    await assert.rejects(window.MedicalCaseCreateApi.guardians(), error => error.status === 403);
    current = actor; listeners['staff-authenticated']();
    assert.equal(window.MedicalCaseCreateApi.canCreate(), mode !== 'invalid');
    assert.equal(button.disabled, mode === 'invalid');
    current = null; listeners['staff-permissions-changed'](); assert.equal(button.disabled, true);
    assert.equal(posts, 0);
  }
});

for (const owner of ['absent', 'pending', 'ready']) test('failed creation transport preserves Session-owned navigation: ' + owner, () => {
  const listeners = {}, scripts = [], order = [];
  let user = null;
  const feedback = { classList: { add() {} } }, submit = { disabled: true };
  const controls = [{ disabled: false }, submit];
  const link = href => ({ href, hidden: false, getAttribute() { return this.href; }, setAttribute() {} });
  const overview = link('staff-dashboard.html'), cases = link('cases.html'), create = link('case-create.html');
  const header = { dataset: {}, querySelector: () => null };
  const document = {
    querySelector: selector => selector === '[data-staff-header]' ? header : owner === 'pending' ? {} : null,
    querySelectorAll: selector => selector.includes('case-create.html?source=api') ? [create] : [overview, cases, create],
    getElementById: id => id === 'case-create-form' ? { querySelectorAll: () => controls } : id === 'create-case-submit' ? submit : feedback,
    addEventListener: (type, handler) => (listeners[type] ||= []).push(handler),
    createElement: () => ({}), head: { append(script) { scripts.push(script); order.push('auth'); } }
  };
  const session = { getCurrentUser: () => user };
  const window = { MedicalCaseMode: { mode: 'api' }, MedicalApiConfig: { caseSource: 'api' },
    ...(owner === 'ready' ? { StaffAuth: session } : {}),
    MedicalCaseCreateDraft: { createContractAdapter: () => ({}), createPreparationClient() {
      order.push('transport'); throw new api.MedicalApiError(0, 'API_ORIGIN_NOT_APPROVED');
    } } };
  const context = { window, document, location: { origin: 'http://fixture.invalid', search: '?source=api' }, URLSearchParams };
  vm.runInNewContext(fs.readFileSync(path.join(root, 'medical-case-create-api.js'), 'utf8'), context);
  assert.equal(scripts.length, owner === 'absent' ? 1 : 0);
  if (owner === 'absent') { assert.equal(scripts[0].src, 'js/staff-auth.js'); assert.deepEqual(order, ['auth', 'transport']); }
  assert.equal(window.MedicalCaseCreateApi, undefined);
  assert(controls.every(control => control.disabled));
  vm.runInNewContext(fs.readFileSync(path.join(root, 'staff-header.js'), 'utf8'), context);
  assert.equal(create.hidden, true);
  window.StaffAuth = session;
  for (const role of ['CASE_MANAGER', 'MEDICAL_STAFF', null]) {
    user = role && { ...actor, role };
    for (const handler of listeners['staff-authenticated'] || []) handler();
    assert.equal(create.hidden, role !== 'CASE_MANAGER');
    assert(controls.every(control => control.disabled));
    assert.equal(create.href, 'case-create.html?source=api');
  }
});

for (const status of [403,404,503]) test('contact page recovers Session after directory ' + status + ' without retaining contacts or retrying GET', async () => {
  const nodes = new Map(), listeners = {}; let access = true, requests = 0, refreshes = 0;
  class Element {
    constructor() { this.events = {}; this.value = ''; this.hidden = false; this.open = false;
      this.classList = { add() {}, toggle() {} }; }
    addEventListener(type, handler) { this.events[type] = handler; }
    querySelectorAll() { return []; }
    replaceChildren() {} append() {} setAttribute() {} focus() {} scrollIntoView() {}
    showModal() { this.open = true; } close() { this.open = false; }
  }
  const get = id => { if (!nodes.has(id)) nodes.set(id, new Element()); return nodes.get(id); };
  const changed = () => listeners['medical-create-access-changed']?.();
  const window = { MedicalCaseMode: { mode: 'api' },
    MedicalContactSelection: require('../EarlyInterventionCare.Api/wwwroot/js/medical-contact-selection.js'),
    StaffAuth: { getCurrentUser: () => access ? actor : null, getPermissionState: () => 'error' },
    MedicalCaseCreateApi: { canCreate: () => access,
      guardians: async () => { requests++; access = false; changed(); throw new api.MedicalApiError(status, 'DIRECTORY_FAILURE'); },
      refresh: async () => { refreshes++; access = true; changed(); } } };
  vm.runInNewContext(fs.readFileSync(path.join(root, 'case-create-contacts.js'), 'utf8'), {
    window, location: { search: '?source=api' }, URLSearchParams,
    document: { getElementById: get, createElement: () => new Element(), addEventListener: (type, handler) => { listeners[type] = handler; } }
  });
  get('choose-contact').events.click();
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(requests, 1); assert.equal(refreshes, 1);
  assert.equal(get('contact-picker').open, false);
  assert.equal(get('choose-contact').disabled, false);
  assert.equal(get('case-create-feedback').textContent, '無法讀取聯絡人清單，請重新查詢。');
  assert.equal(get('selected-contact').textContent, '尚未選擇聯絡人');
});
