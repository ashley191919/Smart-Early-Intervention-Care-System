'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const draft = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js');
const { createStore } = require('../EarlyInterventionCare.Api/wwwroot/js/medical-contact-selection.js');
const { createFixture, initial, form, session } = require('./MedicalExistingContactFixtures.js');
const { createExistingContactPreviewServer } = require('./MedicalExistingContactPreviewServer.cjs');
const adapter = draft.createContractAdapter(), today = '2026-11-30';
const selected = (patch = {}) => ({ ...form, contactMode: 'existing', existingPrimaryContact: {
  guardianId: initial[0].guardianId, revision: 0, relationship: 'mother', ...patch } });
const setup = (options = {}) => {
  const fixture = createFixture(options);
  const store = createStore({ canSelect: options.canCreate || (() => true), loadPage: fixture.client.guardians });
  return { fixture, store };
};

test('new mode retains original nested nine fields and optional nulls', () => {
  const value = adapter.request(form, today);
  assert.deepEqual(Object.keys(value), ['childName', 'sex', 'birthDate', 'nationalId', 'address', 'primaryContact']);
  assert.equal(value.address, null); assert.equal(value.primaryContact.email, null);
});
test('existing mode permits Guardian revision zero, discards hidden fields and sends only three selected values', () => {
  const input = selected({ displayName: 'forged', phone: 'bad', email: 'bad', ParentUserId: 'forged', BoundAtUtc: 'forged' });
  input.contactName = ''; input.phone = 'invalid hidden value'; input.email = 'bad'; input.relationship = '';
  const before = structuredClone(input), value = adapter.request(input, today);
  assert.deepEqual(value.existingPrimaryContact, { guardianId: initial[0].guardianId, revision: 0, relationship: 'MOTHER' });
  assert.equal(Object.hasOwn(value, 'primaryContact'), false); assert.equal(value.address, null);
  assert.deepEqual(input, before);
});
for (const revision of [undefined, null, -1, 0.1, '0', 4294967296]) test('reject missing or invalid Guardian revision ' + revision, () => {
  assert.throws(() => adapter.request(selected({ revision }), today), e => e.code === 'INVALID_INPUT');
});
for (const guardianId of ['', 'DEMO-001', '00000000-0000-0000-0000-000000000000']) test('reject invented Guardian ID ' + guardianId, () => {
  assert.throws(() => adapter.request(selected({ guardianId }), today));
});
test('both modes reject a second contact object or unsupported mode', () => {
  for (const value of [{ ...selected(), primaryContact: {} }, { ...form, existingPrimaryContact: {} },
    { ...form, contactMode: 'unknown' }, { ...selected(), existingPrimaryContact: null }])
    assert.throws(() => adapter.request(value, today));
});
test('Guardian response validates bare row including nullable Email and strips extra identity fields', () => {
  assert.deepEqual(draft.guardianDto({ ...initial[0], parentUserId: 'forged' }), initial[0]);
  for (const patch of [{ revision: undefined }, { revision: null }, { revision: -1 }, { email: undefined },
    { email: ['bad'] }, { guardianId: 'DEMO' }, { displayName: '' }, { phone: 'bad' }])
    assert.throws(() => draft.guardianDto({ ...initial[0], ...patch }), e => e.code === 'INVALID_RESPONSE');
});
test('Guardian GET pages exactly without invented query parameters or totals', async () => {
  const f = createFixture();
  assert.equal((await f.client.guardians()).length, 20);
  assert.equal((await f.client.guardians(2)).length, 3);
  assert.deepEqual(await f.client.guardians(3), []);
  assert.deepEqual(f.calls.map(c => c.route), ['/api/guardians?page=1&pageSize=20', '/api/guardians?page=2&pageSize=20', '/api/guardians?page=3&pageSize=20']);
  const before = f.calls.length;
  for (const page of [0, -1, 100001, 1.5]) await assert.rejects(f.client.guardians(page));
  assert.equal(f.calls.length, before);
});
test('Guardian GET rejects wrapped, duplicate and oversized lists', async () => {
  for (const body of [{ data: initial }, [initial[0], initial[0]], initial]) {
    const client = draft.createPreparationClient({ source: 'api', origin: 'https://uc02.invalid', adapter,
      cookieFetch: async () => new Response(JSON.stringify(body)) });
    await assert.rejects(client.guardians(), e => e.code === 'INVALID_RESPONSE');
  }
});
for (const code of ['INVALID_PRIMARY_CONTACT', 'INVALID_RELATIONSHIP', 'GUARDIAN_NOT_FOUND', 'REVISION_CONFLICT', 'CONTACT_ALREADY_EXISTS', 'DATA_CONFLICT'])
  test('actual backend error maps safely: ' + code, async () => {
    const client = draft.createPreparationClient({ source: 'api', origin: 'https://uc02.invalid', adapter,
      cookieFetch: async () => new Response(JSON.stringify({ code, message: '<untrusted detail>' }), { status: code === 'GUARDIAN_NOT_FOUND' ? 404 : code.startsWith('INVALID') ? 400 : 409 }) });
    const flow = draft.createSubmission({ client, getSession: () => session, canCreate: () => true, navigate: () => assert.fail(), today: () => today });
    const result = await flow.submit(selected());
    assert.equal(result.code, code); assert.doesNotMatch(result.message, /untrusted/);
  });
for (const scenario of ['empty', 'query-failure', 'invalid-response']) test('clear safe state for list scenario ' + scenario, async () => {
  const { store } = setup({ scenario }); store.mode('existing'); await store.load();
  assert.deepEqual(store.snapshot().rows, []);
  assert.equal(store.snapshot().phase, scenario === 'empty' ? 'ready' : 'error');
  assert.equal(store.snapshot().selected, null);
});
test('current-page name/phone search is local and cannot select hidden page IDs', async () => {
  const { fixture, store } = setup(); store.mode('existing'); await store.load();
  store.search('聯絡人 01'); assert.deepEqual(store.visible(), [initial[0]]);
  store.search(initial[1].phone); assert.deepEqual(store.visible(), [initial[1]]);
  store.search('聯絡人 23'); assert.deepEqual(store.visible(), []);
  assert.throws(() => store.choose(initial[22].guardianId));
  assert.equal(fixture.calls.length, 1);
  await store.load(2); assert.equal(store.snapshot().query, '');
  store.choose(initial[22].guardianId); assert.equal(store.snapshot().selected.guardianId, initial[22].guardianId);
});
test('each choice and mode transition requires choosing the child relationship again', async () => {
  const { store } = setup(); store.mode('existing'); await store.load(); store.choose(initial[0].guardianId);
  assert.equal(store.snapshot().relationship, '');
  assert.throws(() => adapter.request({ ...form, ...store.input() }, today));
  store.relationship('mother'); assert.equal(adapter.request({ ...form, ...store.input() }, today).existingPrimaryContact.relationship, 'MOTHER');
  store.choose(initial[1].guardianId); assert.equal(store.snapshot().relationship, '');
  store.relationship('father'); store.mode('new'); store.mode('existing'); assert.equal(store.snapshot().relationship, '');
});
test('selection snapshots cannot mutate stored Guardian revisions or names', async () => {
  const { store } = setup(); store.mode('existing'); await store.load(); store.choose(initial[0].guardianId);
  const copy = store.snapshot(); copy.rows[0].revision = 900; copy.selected.displayName = 'forged';
  assert.equal(store.snapshot().selected.revision, 0); assert.equal(store.snapshot().selected.displayName, initial[0].displayName);
});

for (const [status, message] of [[401, '登入狀態已失效，請重新登入。'], [403, '您無法查詢既有聯絡人。'],
  [404, '目前無法查詢既有聯絡人。'], [409, '聯絡資料已更新，請重新查詢並選擇。']])
  test('directory HTTP ' + status + ' clears the old choice and shows a safe actionable message', async () => {
    let failed = false;
    const store = createStore({ canSelect: () => true, loadPage: async () => {
      if (failed) throw Object.assign(new Error('<private backend detail>'), { status });
      return [initial[0]];
    } });
    store.mode('existing'); await store.load(); store.choose(initial[0].guardianId); store.relationship('mother');
    failed = true; await store.load();
    assert.equal(store.snapshot().selected, null); assert.equal(store.snapshot().relationship, '');
    assert.deepEqual(store.visible(), []); assert.equal(store.snapshot().error, message);
    assert.throws(() => adapter.request({ ...form, ...store.input() }, today));
    failed = false; await store.load(); store.choose(initial[0].guardianId); store.relationship('father');
    assert.equal(adapter.request({ ...form, ...store.input() }, today).existingPrimaryContact.revision, 0);
  });
test('late pages and access revocation cannot reveal stale rows', async () => {
  let resolve, allowed = true;
  const store = createStore({ canSelect: () => allowed, loadPage: () => new Promise(r => { resolve = r; }) });
  store.mode('existing'); const pending = store.load(); store.mode('new'); resolve(initial); await pending;
  assert.equal(store.snapshot().mode, 'new'); assert.deepEqual(store.visible(), []);
  allowed = false; assert.throws(() => store.mode('existing')); assert.throws(() => store.choose(initial[0].guardianId));
});
for (const role of ['MEDICAL_STAFF', 'DOCTOR', 'THERAPIST', 'UNKNOWN', 'PARENT']) test('role ' + role + ' cannot submit or query selection', async () => {
  const f = createFixture({ actor: { ...session, role } });
  assert.equal((await f.flow.submit(selected())).ok, false); assert.equal(f.calls.length, 0);
  await assert.rejects(f.client.guardians(), e => e.status === 403);
  const store = createStore(); assert.throws(() => store.mode('existing'));
});
test('one Guardian creates two distinct mock children without changing contact or copying binding state', async () => {
  const f = createFixture(), before = structuredClone(f.contacts[0]);
  const first = await f.flow.submit(selected()), second = await f.makeSubmission().submit({ ...selected({ relationship: 'grandparent' }), childName: '另一合成孩子' });
  assert.equal(first.ok, true); assert.equal(second.ok, true); assert.notEqual(first.caseId, second.caseId);
  assert.equal(f.contacts.length, 23); assert.deepEqual(f.contacts[0], before);
  assert.equal(f.cases[0].primaryContact.relationship, 'MOTHER'); assert.equal(f.cases[1].primaryContact.relationship, 'GRANDPARENT');
  assert.equal(f.cases.some(c => ['boundAtUtc', 'consent', 'answers'].some(k => Object.hasOwn(c, k))), false);
  assert.equal((await f.client.detail(first.caseId)).guardianId, initial[0].guardianId);
  assert.equal((await f.client.list()).length, 2);
  assert.equal(f.navigations[0], draft.detailHref(first.caseId));
});
for (const scenario of ['stale', 'missing']) test(scenario + ' requires explicit reload, manual reselect and fresh relationship', async () => {
  const { fixture: f, store } = setup({ scenario }); store.mode('existing'); await store.load(); store.choose(initial[0].guardianId); store.relationship('mother');
  const result = await f.flow.submit({ ...form, ...store.input() });
  assert.equal(result.code, scenario === 'stale' ? 'REVISION_CONFLICT' : 'GUARDIAN_NOT_FOUND');
  store.invalidate(); assert.equal(store.snapshot().selected, null);
  assert.throws(() => adapter.request({ ...form, ...store.input() }, today));
  const count = f.calls.filter(c => c.method === 'POST').length;
  await store.load(); assert.equal(f.calls.filter(c => c.method === 'POST').length, count);
  store.choose(store.snapshot().rows[0].guardianId); store.relationship('father');
  assert.equal((await f.flow.submit({ ...form, ...store.input() })).ok, true);
});
test('duplicate phone has exact instruction and never merges, chooses or repeats automatically', async () => {
  const f = createFixture({ scenario: 'duplicate' });
  const result = await f.flow.submit(form);
  assert.equal(result.message, '此聯絡人手機已存在，請確認是否要選用既有聯絡人。');
  assert.equal(f.calls.length, 1); assert.equal(f.contacts.length, 23); assert.equal(f.cases.length, 0);
});
for (const scenario of ['network', 'unavailable', 'expired', 'csrf', 'validation', 'data-conflict']) test('safe submit failure ' + scenario, async () => {
  const f = createFixture({ scenario }), result = await f.flow.submit(selected());
  assert.equal(result.ok, false); assert.equal(f.navigations.length, 0); assert.equal(f.cases.length, 0);
  assert.equal(f.calls.length, 1);
  if (['network', 'unavailable'].includes(scenario)) {
    assert.equal(result.outcomeUnknown, true); assert.equal((await f.flow.submit(selected())).code, 'DUPLICATE_SUBMISSION');
  }
  if (scenario === 'validation') assert.equal(result.code, 'HTTP_ERROR');
});
test('existing-contact double click dispatches one POST only', async () => {
  let release;
  const f = createFixture({ pending: new Promise(r => { release = r; }) });
  const first = f.flow.submit(selected()); assert.equal((await f.flow.submit(selected())).code, 'DUPLICATE_SUBMISSION');
  release(); assert.equal((await first).ok, true); assert.equal(f.calls.length, 1);
});
test('201 must preserve the selected Guardian identity, revision and child relationship', async () => {
  const f = createFixture(); await f.flow.submit(selected());
  for (const patch of [{ guardianId: initial[1].guardianId }, { revision: 1 }, { relationship: 'FATHER' }]) {
    const body = { ...f.cases[0], primaryContact: { ...f.cases[0].primaryContact, ...patch } };
    const client = draft.createPreparationClient({ source: 'api', origin: 'https://uc02.invalid', adapter,
      cookieFetch: async () => new Response(JSON.stringify(body), { status: 201, headers: { Location: '/api/cases/' + body.caseId } }) });
    const flow = draft.createSubmission({ client, getSession: () => session, canCreate: () => true, navigate: () => assert.fail(), today: () => today });
    const result = await flow.submit(selected()); assert.equal(result.code, 'INVALID_RESPONSE'); assert.equal(result.outcomeUnknown, true);
    assert.equal((await flow.submit(selected())).code, 'DUPLICATE_SUBMISSION');
  }
});
test('isolated host alone injects transport and all real /api routes stay disabled', async () => {
  const server = createExistingContactPreviewServer();
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const origin = 'http://127.0.0.1:' + server.address().port;
  try {
    const normal = await (await fetch(origin + '/case-create.html?previewActor=manager')).text();
    assert.match(normal, /__uc02-runtime/); assert.match(normal, /medical-demo-role-ui/);
    const api = await (await fetch(origin + '/case-create.html?source=api')).text();
    assert.doesNotMatch(api, /__uc02-runtime|medical-role-fixture/);
    for (const [route, method] of [['/api/guardians?page=1&pageSize=20', 'GET'], ['/api/cases', 'POST']])
      assert.equal((await fetch(origin + route, { method })).status, 503);
    const html = fs.readFileSync(path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/case-create.html'), 'utf8');
    assert.doesNotMatch(html, /__uc02|MedicalExistingContactFixtures/);
  } finally { await new Promise(resolve => server.close(resolve)); }
});
