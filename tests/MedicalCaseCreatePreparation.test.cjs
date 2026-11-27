'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const draft = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js');
const { form, actor, caseId, detail, staffHarness } = require('./MedicalCaseCreateFixtures.cjs');
const today = '2026-11-27';
const adapter = (overrides = {}) => draft.createContractAdapter({ emptyAddress: '', emptyEmail: null, ...overrides });
const errorCode = code => error => error.code === code;
function client(harness, overrides = {}) {
  return draft.createPreparationClient({ adapter: adapter(), cookieFetch: harness.auth.cookieFetch,
    source: 'api', origin: 'https://localhost:7127', ...overrides });
}
function submission(harness, overrides = {}) {
  return draft.createSubmission({ client: client(harness), getSession: harness.auth.getCurrentUser,
    // Explicit test-only write grant. case.read and staff roles never imply create permission.
    canCreate: () => true, today: () => today, navigate: href => harness.redirects.push(href), ...overrides });
}

test('no production page or existing create handler loads the preparation module or enables a POST', () => {
  const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot');
  for (const file of fs.readdirSync(root).filter(file => file.endsWith('.html')))
    assert.doesNotMatch(fs.readFileSync(path.join(root, file), 'utf8'), /medical-case-create-adapter/);
  const html = fs.readFileSync(path.join(root, 'case-create.html'), 'utf8');
  const controls = [...html.matchAll(/<(?:input|select)[^>]*class="create-field-control"[^>]*>/g)].map(match => match[0]);
  assert.deepEqual(controls.map(value => value.match(/name="([^"]+)"/)[1]), Object.keys(form));
  for (const field of ['address', 'email']) assert.doesNotMatch(controls.find(value => value.includes(`name="${field}"`)), /\brequired\b/);
  assert.doesNotMatch(fs.readFileSync(path.join(root, 'js/case-create.js'), 'utf8'), /cookieFetch|fetch\(|MedicalCaseCreateDraft/);
  assert.match(fs.readFileSync(path.join(root, 'js/medical-config.js'), 'utf8'), /caseSource: "demo"/);
});

test('request contains exactly nine mapped fields, with no client identity or audit fields', () => {
  const input = { ...form, childName: ' 測試\n幼兒 ', nationalId: ' a123456789 ', phone: '0912-000-000', caseId: 'DEMO-001', organizationId: 'forged' };
  const before = structuredClone(input), value = adapter().request(input, today);
  assert.deepEqual(value, { childName: '測試\n幼兒', sex: 'MALE', birthDate: form.birthDate,
    nationalId: form.nationalId, address: '', contactName: form.contactName, relationship: 'MOTHER', phone: form.phone, email: null });
  assert.deepEqual(input, before);
});

for (const [gender, sex] of Object.entries({ male: 'MALE', female: 'FEMALE', unspecified: 'UNKNOWN' }))
  test('gender mapping ' + gender, () => assert.equal(adapter().request({ ...form, gender }, today).sex, sex));
for (const relationship of ['father', 'mother', 'grandparent', 'relative', 'other'])
  test('relationship mapping ' + relationship, () => assert.equal(adapter().request({ ...form, relationship }, today).relationship, relationship.toUpperCase()));
for (const field of ['childName', 'gender', 'birthDate', 'nationalId', 'contactName', 'relationship', 'phone'])
  test('required field ' + field, () => {
    for (const value of ['', '   ', undefined, null])
      assert.ok(draft.validateForm({ ...form, [field]: value }, today).errors[field]);
  });
for (const value of ['2026-02-30', '2025-02-29', '0000-01-01', '2026-11-28', '2026/11/01', 'not-date'])
  test('reject invalid/future date ' + value, () => assert.ok(draft.validateForm({ ...form, birthDate: value }, today).errors.birthDate));
test('valid leap date and Taipei midnight boundary', () => {
  assert.equal(draft.validateForm({ ...form, birthDate: '2024-02-29' }, today).valid, true);
  assert.equal(draft.taipeiToday(new Date('2026-11-26T16:00:00Z')), today);
});
for (const [field, values] of Object.entries({ gender: ['MALE', '__proto__'], relationship: ['MOTHER', '__proto__'],
  nationalId: ['A123456788', 'A823456789', 'A1234567890'], phone: ['0812000000', '09120000000'], email: ['a@', 'not-email', 'a b@example.invalid'] }))
  test('reject malformed ' + field, () => {
    for (const value of values) assert.ok(draft.validateForm({ ...form, [field]: value }, today).errors[field]);
  });
test('empty wire policies must be explicit and both candidate combinations are covered', () => {
  assert.throws(() => draft.createContractAdapter(), errorCode('CONTRACT_UNCONFIRMED'));
  assert.equal(adapter().request(form, today).email, null);
  const other = adapter({ emptyAddress: null, emptyEmail: '' }).request(form, today);
  assert.equal(other.address, null); assert.equal(other.email, '');
  assert.equal(draft.validateForm({ ...form, address: undefined, email: null }, today).valid, true);
  const filled = adapter().request({ ...form, address: ' 新北市測試路1號 ', email: ' test@example.invalid ' }, today);
  assert.equal(filled.address, '新北市測試路1號'); assert.equal(filled.email, 'test@example.invalid');
});

test('contact maps safe values; missing Email does not reject the child', () => {
  const value = adapter().detail(detail, caseId);
  assert.equal(value.name, '測○○○1'); assert.equal(value.contactName, '測○○長');
  assert.equal(value.relationship, '母親'); assert.equal(value.phone, '0912***000');
  assert.equal(value.email, 't***@example.invalid');
  for (const email of [null, '', undefined]) {
    const mapped = adapter().detail({ ...detail, primaryContact: { ...detail.primaryContact, email } }, caseId);
    assert.equal(mapped.email, '未提供'); assert.equal(mapped.primaryContactState, 'provided');
  }
});
test('null, omitted or invalid contacts cannot substitute Demo values or fail valid child data', () => {
  for (const primaryContact of [null, undefined, {}, 'bad', { ...detail.primaryContact, phone: 'bad' },
    { ...detail.primaryContact, email: ['test@example.invalid'] }]) {
    const value = adapter().detail({ ...detail, primaryContact }, caseId);
    assert.equal(value.id, caseId); assert.equal(value.contactName, '未提供'); assert.equal(value.email, '未提供');
  }
  assert.throws(() => adapter().detail({ ...detail, caseId: 'bad' }, caseId), errorCode('INVALID_RESPONSE'));
  assert.throws(() => adapter().detail(detail, '20000000-0000-4000-8000-000000000002'), errorCode('INVALID_RESPONSE'));
});
test('unconfirmed response names are configured only in the adapter', () => {
  const mapped = adapter({ createdIdField: 'id', contactFields: { container: 'mainContact', name: 'name' } });
  assert.equal(mapped.created({ id: caseId }).caseId, caseId);
  assert.equal(mapped.detail({ ...detail, mainContact: { ...detail.primaryContact, name: '測試家長' } }, caseId).contactName, '測○○長');
  assert.throws(() => adapter().created({ id: caseId }), errorCode('INVALID_RESPONSE'));
});

test('mock POST uses existing StaffAuth CSRF then navigates; detail and returning list each issue a fresh GET', async () => {
  const h = await staffHarness({ prefix: '/gateway' }), reads = client(h), flow = submission(h, { client: reads });
  const result = await flow.submit(form);
  assert.equal(result.ok, true); assert.deepEqual(h.redirects, [draft.detailHref(caseId)]);
  assert.equal(h.calls.filter(call => call.options.method === 'GET' && call.url.includes('/api/cases/')).length, 0);
  const loaded = await reads.detail(result.caseId); await reads.list();
  assert.equal(loaded.name, '測○○○1'); // Server fixture, never the submitted child's value.
  assert.deepEqual(h.calls.map(call => call.url), ['/gateway/api/auth/me', '/gateway/api/auth/csrf', '/gateway/api/cases',
    '/gateway/api/cases/' + caseId, '/gateway/api/cases?page=1&pageSize=20']);
  const post = h.calls[2];
  assert.equal(new Headers(post.options.headers).get('X-EarlyCare-CSRF'), 'synthetic-csrf');
  assert.equal(post.options.credentials, 'same-origin'); assert.equal(post.options.redirect, 'error');
  assert.equal(new Headers(post.options.headers).has('Authorization'), false);
  assert.equal((await flow.submit(form)).code, 'DUPLICATE_SUBMISSION');
});
test('invalid form never dispatches, navigates, truncates or mutates entered data', async () => {
  const h = await staffHarness(), input = { ...form, childName: ' ', phone: 'bad', email: 'bad' }, before = structuredClone(input);
  const result = await submission(h).submit(input);
  assert.equal(result.ok, false); assert.equal(result.code, 'INVALID_INPUT');
  assert.ok(result.fields.phone); assert.deepEqual(input, before);
  assert.equal(h.calls.length, 1); assert.deepEqual(h.redirects, []);
});
test('no Session, non-medical role or missing create grant never dispatches POST', async () => {
  for (const session of [null, { ...actor, role: 'PARENT' }, { ...actor, role: 'TEACHER' }, { ...actor, role: 'ADMIN' }]) {
    const h = await staffHarness({ session });
    assert.equal((await submission(h).submit(form)).status, 401);
    assert.equal(h.calls.length, 1);
  }
  const h = await staffHarness();
  assert.equal((await submission(h, { canCreate: undefined }).submit(form)).status, 403);
  assert.equal(h.calls.length, 1); // A read permission never provides the write grant.
});
for (const failure of [400, 401, 403, 409, 429, 500, 503, 'network'])
  test('POST failure ' + failure + ' preserves input, gives no success and never auto-retries', async () => {
    const h = await staffHarness({ failure }), flow = submission(h), input = structuredClone(form), before = structuredClone(input);
    const result = await flow.submit(input);
    assert.equal(result.ok, false); assert.deepEqual(input, before);
    assert.doesNotMatch(result.message, /untrusted server detail/);
    assert.equal(h.calls.filter(call => call.options.method === 'POST').length, 1);
    if (failure === 401) assert.match(h.redirects[0], /staff-login\.html\?source=api/);
    else assert.deepEqual(h.redirects, []);
    if (failure === 'network' || failure >= 500) {
      assert.equal(result.outcomeUnknown, true);
      assert.equal((await flow.submit(input)).code, 'DUPLICATE_SUBMISSION');
    }
  });
test('failure to acquire CSRF never sends the business POST', async () => {
  const h = await staffHarness({ csrfFailure: 403 });
  assert.equal((await submission(h).submit(form)).ok, false);
  assert.equal(h.calls.filter(call => call.options.method === 'POST').length, 0);
});
for (const createdBody of [null, [], {}, { caseId: 'DEMO-001' }, { caseId: '00000000-0000-0000-0000-000000000000' }, { caseId: 'javascript:bad' }, { caseId: 42 }])
  test('201 with invalid identity ' + JSON.stringify(createdBody) + ' never navigates', async () => {
    const h = await staffHarness({ createdBody });
    assert.equal((await submission(h).submit(form)).code, 'INVALID_RESPONSE');
    assert.deepEqual(h.redirects, []);
  });
test('unexpected success status is not accepted as a confirmed create', async () => {
  const h = await staffHarness({ postStatus: 200 });
  assert.equal((await submission(h).submit(form)).code, 'INVALID_RESPONSE'); assert.deepEqual(h.redirects, []);
});
test('non-JSON success never navigates or automatically repeats the write', async () => {
  const h = await staffHarness(), flow = submission(h, { client: client(h, {
    cookieFetch: async () => new Response('<html>unexpected</html>', { status: 201 }) }) });
  assert.equal((await flow.submit(form)).code, 'INVALID_RESPONSE');
  assert.equal((await flow.submit(form)).code, 'DUPLICATE_SUBMISSION');
  assert.deepEqual(h.redirects, []);
});
test('fresh detail failure cannot display the POST input or substitute Demo data', async () => {
  const h = await staffHarness({ detailFailure: 503 }), reads = client(h);
  const created = await submission(h, { client: reads }).submit(form);
  assert.equal(created.ok, true);
  await assert.rejects(reads.detail(created.caseId), error => error.status === 503);
  assert.equal(h.calls.filter(call => call.options.method === 'POST').length, 1);
});
test('concurrent clicks dispatch only one POST', async () => {
  let release;
  const h = await staffHarness({ pendingPost: new Promise(resolve => { release = resolve; }) }), flow = submission(h);
  const first = flow.submit(form);
  assert.equal((await flow.submit(form)).code, 'DUPLICATE_SUBMISSION');
  release(); assert.equal((await first).ok, true);
  assert.equal(h.calls.filter(call => call.options.method === 'POST').length, 1);
});
test('Session replacement while POST is pending cannot navigate using the new identity', async () => {
  let release, current = actor;
  const h = await staffHarness({ pendingPost: new Promise(resolve => { release = resolve; }) });
  const flow = submission(h, { getSession: () => current }), first = flow.submit(form);
  current = { ...actor, userId: '10000000-0000-4000-8000-000000000002' };
  release(); assert.equal((await first).code, 'SESSION_CHANGED'); assert.deepEqual(h.redirects, []);
});
test('transport dependencies and API HTTPS mode fail closed, including cross-origin attempts', async () => {
  const h = await staffHarness();
  assert.throws(() => draft.createPreparationClient(), errorCode('API_MODE_REQUIRED'));
  assert.throws(() => client(h, { source: 'demo' }), errorCode('API_MODE_REQUIRED'));
  assert.throws(() => client(h, { origin: 'http://localhost:7127' }), errorCode('API_ORIGIN_NOT_APPROVED'));
  assert.throws(() => client(h, { cookieFetch: undefined }), errorCode('CONTRACT_UNCONFIRMED'));
  await assert.rejects(h.auth.cookieFetch('https://another.invalid/api/cases', { method: 'POST' }), errorCode('API_ORIGIN_NOT_APPROVED'));
  assert.equal(h.calls.length, 1);
});
