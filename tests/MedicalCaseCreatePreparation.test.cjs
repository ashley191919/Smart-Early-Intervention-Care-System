'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const draft = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js');
const { form, actor, caseId, detail, staffHarness } = require('./MedicalCaseCreateFixtures.cjs');
const today = '2026-11-27';
const adapter = (overrides = {}) => draft.createContractAdapter({ emptyAddress: null, emptyEmail: null, ...overrides });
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

test('API create page loads the Cookie client with API as the candidate default', () => {
  const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot');
  const html = fs.readFileSync(path.join(root, 'case-create.html'), 'utf8');
  assert.match(html, /medical-case-create-adapter/);
  assert.match(html, /medical-case-create-api/);
  assert.match(fs.readFileSync(path.join(root, 'js/case-create.js'), 'utf8'), /MedicalCaseMode\?\.mode === "api"\) return/);
  assert.match(fs.readFileSync(path.join(root, 'js/medical-config.js'), 'utf8'), /caseSource: "api"/);
  const controls = [...html.matchAll(/<(?:input|select)[^>]*class="create-field-control"[^>]*>/g)].map(match => match[0]);
  assert.deepEqual(controls.map(value => value.match(/name="([^\"]+)"/)[1]), Object.keys(form));
});

test('request contains exactly nine mapped fields, with no client identity or audit fields', () => {
  const input = { ...form, childName: ' 測試\n幼兒 ', nationalId: ' a123456789 ', phone: '0912-000-000', caseId: 'DEMO-001', organizationId: 'forged' };
  const before = structuredClone(input), value = adapter().request(input, today);
  assert.deepEqual(value, { childName: '測試\n幼兒', sex: 'MALE', birthDate: form.birthDate,
    nationalId: form.nationalId, address: null, primaryContact: { displayName: form.contactName, relationship: 'MOTHER', phone: form.phone, email: null } });
  assert.deepEqual(input, before);
});

for (const [gender, sex] of Object.entries({ male: 'MALE', female: 'FEMALE', unspecified: 'UNKNOWN' }))
  test('gender mapping ' + gender, () => assert.equal(adapter().request({ ...form, gender }, today).sex, sex));
for (const relationship of ['father', 'mother', 'grandparent', 'relative', 'other'])
  test('relationship mapping ' + relationship, () => assert.equal(adapter().request({ ...form, relationship }, today).primaryContact.relationship, relationship.toUpperCase()));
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
test('fixed nullable wire policies and nested contact cannot be overridden', () => {
  assert.equal(draft.createContractAdapter().request(form, today).address, null);
  assert.equal(adapter().request(form, today).primaryContact.email, null);
  assert.throws(() => adapter({ emptyAddress: '' }), errorCode('CONTRACT_UNCONFIRMED'));
  assert.throws(() => adapter({ contactFields: { name: 'name' } }), errorCode('CONTRACT_UNCONFIRMED'));
  const filled = adapter().request({ ...form, address: ' 測試地址 ', email: ' test@example.invalid ' }, today);
  assert.equal(filled.address, '測試地址'); assert.equal(filled.primaryContact.email, 'test@example.invalid');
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
test('fixed success DTO requires NEW, revision zero and a complete primary contact', () => {
  for (const body of [{ caseId }, { ...detail, primaryContact: null }, { ...detail, caseStatus: 'COMPLETED' },
    { ...detail, revision: 1 }, { ...detail, primaryContact: { ...detail.primaryContact, guardianId: 'bad' } }])
    assert.throws(() => adapter().created(body), errorCode('INVALID_RESPONSE'));
});

test('mock POST uses existing StaffAuth CSRF then navigates; detail and returning list each issue a fresh GET', async () => {
  const h = await staffHarness({ prefix: '/gateway' }), reads = client(h), flow = submission(h, { client: reads });
  const result = await flow.submit(form);
  assert.equal(result.ok, true); assert.deepEqual(h.redirects, [draft.detailHref(caseId)]);
  assert.equal(h.calls.filter(call => call.options.method === 'GET' && call.url.includes('/api/cases/')).length, 0);
  const loaded = await reads.detail(result.caseId); await reads.list();
  assert.deepEqual(JSON.parse(h.calls.find(c => c.options.method === 'POST').options.body), adapter().request(form, today));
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

test('MEDICAL_STAFF cannot create even with a caller supplied write callback', async () => {
  const h = await staffHarness({ session: { ...actor, role: 'MEDICAL_STAFF' } });
  assert.equal((await submission(h).submit(form)).status, 403);
  assert.equal(h.calls.length, 1);
});
test('duplicate phone preserves conflict and never retries or links another guardian', async () => {
  const h = await staffHarness({ failure: 409 });
  assert.equal((await submission(h).submit(form)).code, 'CONTACT_ALREADY_EXISTS');
  assert.equal(h.calls.filter(c => c.options.method === 'POST').length, 1);
  assert.equal(h.calls.some(c => c.url.includes('/guardians')), false);
});
test('length limits and 120-year date floor match producer validation', () => {
  for (const [field, max] of Object.entries({ childName: 100, contactName: 100, address: 300, email: 254 }))
    assert.ok(draft.validateForm({ ...form, [field]: 'x'.repeat(max + 1) }, today).errors[field]);
  assert.equal(draft.validateForm({ ...form, birthDate: '1906-11-27' }, today).valid, true);
  assert.ok(draft.validateForm({ ...form, birthDate: '1906-11-26' }, today).errors.birthDate);
});
test('phone normalization accepts +886 and rejects arbitrary punctuation or letters', () => {
  assert.equal(adapter().request({ ...form, phone: '+886 912-000-000' }, today).primaryContact.phone, form.phone);
  for (const phone of ['abc0912000000', '(0912)000000', '0912/000/000'])
    assert.ok(draft.validateForm({ ...form, phone }, today).errors.phone);
});
test('nullable address, all eight contact fields, legacy omission and invalid metadata', () => {
  const value = adapter().detail({ ...detail, address: null }, caseId);
  assert.equal(value.address, '未提供'); assert.equal(value.guardianId, detail.primaryContact.guardianId);
  assert.equal(value.contactRevision, 0); assert.equal(value.isPrimaryContact, true); assert.equal(value.linkStatus, 'ACTIVE');
  const legacy = { ...detail }; delete legacy.primaryContact;
  assert.equal(adapter().detail(legacy, caseId).primaryContactState, 'omitted');
  assert.equal(adapter().detail({ ...detail, primaryContact: null }, caseId).primaryContactState, 'none');
  for (const patch of [{ guardianId: null }, { revision: -1 }, { isPrimaryContact: false }, { linkStatus: 'REVOKED' }])
    assert.equal(adapter().detail({ ...detail, primaryContact: { ...detail.primaryContact, ...patch } }, caseId).primaryContactState, 'invalid');
});
test('list null contact does not suppress the subsequent fresh detailed contact', async () => {
  const h = await staffHarness({ detailBody: { ...detail, address: null } });
  const original = h.auth.cookieFetch;
  const reads = client(h, { cookieFetch: (url, options) => url.includes('?page=')
    ? Promise.resolve(new Response(JSON.stringify([{ ...detail, address: null, primaryContact: null }]))) : original(url, options) });
  const rows = await reads.list(); assert.equal(rows[0].address, '未提供');
  assert.equal(rows[0].primaryContact, null);
  assert.equal((await reads.detail(caseId)).primaryContactState, 'provided');
});

test('201 Location must identify the same case on the approved origin', async () => {
  for (const location of [null, 'https://other.invalid/api/cases/' + caseId, '/api/cases/20000000-0000-4000-8000-000000000002', '/api/cases/' + caseId + '?token=synthetic']) {
    const h = await staffHarness({ location }), flow = submission(h);
    assert.equal((await flow.submit(form)).code, 'INVALID_RESPONSE');
    assert.equal((await flow.submit(form)).code, 'DUPLICATE_SUBMISSION');
    assert.deepEqual(h.redirects, []);
  }
});
test('response accepts producer legacy GUARDIAN and CAREGIVER relationship codes', () => {
  for (const relationship of ['GUARDIAN', 'CAREGIVER'])
    assert.equal(adapter().detail({ ...detail, primaryContact: { ...detail.primaryContact, relationship } }, caseId).primaryContactState, 'provided');
});

const maskedGuardian=(phone,n=1)=>({guardianId:'30000000-0000-4000-8000-'+String(n).padStart(12,'0'),displayName:'合○人'+n,phone,email:'s***@example.invalid',revision:n+4});
for(const [label,phone]of [['partial mask','0912******'],['non-mobile prefix mask','0000******'],['exact full mask','******']])test('guardian phone compatibility: '+label,()=>{
 const source=maskedGuardian(phone),before=JSON.stringify(source),dto=draft.guardianDto(source);assert.ok(dto.phone===phone,'phone preserved verbatim');assert.equal(dto.guardianId,source.guardianId);assert.equal(dto.revision,source.revision);assert.equal(dto.email,source.email);assert.equal(JSON.stringify(source),before);
});
for(const phone of ['0912345678','0000000000','0912***000','09********','0912＊＊＊＊＊＊','0912○○○○○○','0912*****','0912*******','0000******\n',' 0000******','0000****** ','ABCD******','*****','*******','**********',' ******','****** ','***123','bad','',null,123])test('guardian malformed phone remains rejected '+String(phone),()=>assert.throws(()=>draft.guardianDto(maskedGuardian(phone)),errorCode('INVALID_RESPONSE')));
test('guardian metadata, revision and email validation remain strict',()=>{for(const patch of [{guardianId:'invalid'},{displayName:''},{revision:-1},{revision:1.5},{revision:4294967296},{email:'invalid-email'}])assert.throws(()=>draft.guardianDto({...maskedGuardian('******'),...patch}),errorCode('INVALID_RESPONSE'));});
test('mixed masks load, search, paginate, select and preserve identity-only create input',async()=>{
 const rows=[maskedGuardian('0912******'),maskedGuardian('******',2),maskedGuardian('0000******',3)],calls=[];
 const reads=draft.createPreparationClient({source:'api',origin:'https://synthetic.invalid',adapter:adapter(),cookieFetch:async(url)=>{calls.push(url);return Response.json(new URL(url,'https://synthetic.invalid').searchParams.get('page')==='1'?rows:[maskedGuardian('0933******',3)]);}});
 const selection=require('../EarlyInterventionCare.Api/wwwroot/js/medical-contact-selection.js').createStore({canSelect:()=>true,loadPage:reads.guardians});selection.mode('existing');await selection.load(1);assert.equal(selection.snapshot().phase,'ready');assert.equal(selection.visible().length,3);assert.deepEqual(selection.visible().map(row=>row.phone),rows.map(row=>row.phone));selection.search('******');assert.equal(selection.visible().length,3);selection.search('合○人2');assert.equal(selection.visible().length,1);selection.choose(rows[1].guardianId);selection.relationship('mother');
 const request=adapter().request({...form,...selection.input()},today);assert.deepEqual(request.existingPrimaryContact,{guardianId:rows[1].guardianId,revision:rows[1].revision,relationship:'MOTHER'});assert.equal(Object.hasOwn(request,'primaryContact'),false);assert.equal(Object.hasOwn(request.existingPrimaryContact,'phone'),false);assert.equal(Object.hasOwn(request.existingPrimaryContact,'email'),false);
 await selection.load(2);assert.equal(selection.visible().length,1);assert.equal(selection.visible()[0].guardianId,maskedGuardian('0933******',3).guardianId);assert.deepEqual(calls,['/api/guardians?page=1&pageSize=20','/api/guardians?page=2&pageSize=20']);
});
test('duplicate guardian IDs, invalid page and HTTP failures remain rejected',async()=>{
 for(const mode of ['duplicate',401,403,409,503]){let calls=0;const reads=draft.createPreparationClient({source:'api',origin:'https://synthetic.invalid',adapter:adapter(),cookieFetch:async()=>{calls++;return Response.json(mode==='duplicate'?[maskedGuardian('******'),maskedGuardian('0912******')]:{code:'SYNTHETIC_FAILURE'},{status:typeof mode==='number'?mode:200});}});await assert.rejects(reads.guardians(1),mode==='duplicate'?errorCode('INVALID_RESPONSE'):e=>e.status===mode);await assert.rejects(reads.guardians(0),errorCode('INVALID_PAGE'));assert.equal(calls,1);}
});

for(const nationalId of ['A*******89','**********',null])test('create response accepts backend national ID mask '+String(nationalId),()=>{assert.equal(adapter().created({...detail,nationalId,caseStatus:'NEW',revision:0,primaryContact:{...detail.primaryContact,phone:'******'}}).caseId,caseId);});
test('create response still rejects malformed masks and invalid metadata',()=>{for(const nationalId of ['A******89','A*******8X','*********',' A*******89','A*******89 ','A123456788'])assert.throws(()=>adapter().created({...detail,nationalId,caseStatus:'NEW',revision:0}),errorCode('INVALID_RESPONSE'));for(const patch of [{caseStatus:'COMPLETED'},{revision:1},{caseId:'invalid'},{primaryContact:{...detail.primaryContact,phone:'*****'}}])assert.throws(()=>adapter().created({...detail,nationalId:'A*******89',caseStatus:'NEW',revision:0,...patch}),errorCode('INVALID_RESPONSE'));});
test('user input never accepts response masks as new identity data',()=>{for(const nationalId of ['A*******89','**********'])assert.ok(draft.validateForm({...form,nationalId},today).errors.nationalId);for(const phone of ['******','0912******','0000******','0000000000'])assert.ok(draft.validateForm({...form,phone},today).errors.phone);assert.equal(draft.validateForm({...form,phone:'0912345678'},today).valid,true);});
test('masked backend 201 confirms create and navigates once with unchanged existing Guardian identity',async()=>{const primaryContact={...detail.primaryContact,phone:'******'},h=await staffHarness({createdBody:{...detail,nationalId:'A*******89',caseStatus:'NEW',revision:0,primaryContact}}),flow=submission(h);const result=await flow.submit({...form,contactMode:'existing',existingPrimaryContact:{guardianId:primaryContact.guardianId,revision:primaryContact.revision,relationship:'mother'}});assert.equal(result.ok,true);assert.deepEqual(h.redirects,[draft.detailHref(caseId)]);const posts=h.calls.filter(c=>c.options.method==='POST');assert.equal(posts.length,1);assert.deepEqual(JSON.parse(posts[0].options.body).existingPrimaryContact,{guardianId:primaryContact.guardianId,revision:primaryContact.revision,relationship:'MOTHER'});assert.equal(JSON.parse(posts[0].options.body).primaryContact,undefined);});
