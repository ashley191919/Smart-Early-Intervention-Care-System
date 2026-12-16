'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { once } = require('node:events');
const api = require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');
const model = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-model.js');
const draft = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js');
const { records } = require('./MedicalCaseFixtures.cjs');
const { contact, contactRecord } = require('./MedicalPrimaryContactFixtures.cjs');
const { createMedicalCasePreviewServer } = require('./MedicalCasePreviewServer.cjs');

test('Mock HTTP detail displays API contact and clears it on null/invalid/omitted responses', async () => {
  const server = createMedicalCasePreviewServer(); server.listen(0, '127.0.0.1'); await once(server, 'listening');
  const origin = 'http://127.0.0.1:' + server.address().port;
  let scenario = 'contact';
  const store = model.createStore(model.createApiAdapter(api.createClient({ cookieFetch: url => fetch(origin + url,
    { headers: { Referer: origin + '/case-detail.html?scenario=' + scenario } }) })));
  try {
    await store.detail(records[0].caseId);
    let value = store.snapshot().detail;
    assert.equal(value.contactName, '王○美'); assert.equal(value.phone, '0912***000');
    assert.equal(value.email, 's***@example.invalid'); assert.equal(value.relationship, '母親');
    assert.equal(value.revision, 7); assert.equal(value.contactRevision, 9);
    for (const raw of [contact.displayName, contact.phone, contact.email]) assert.equal(JSON.stringify(store.snapshot()).includes(raw), false);
    for (const next of ['contact-no-email', 'contact-none', 'contact-invalid', 'omitted', 'contact']) {
      scenario = next; await store.detail(records[0].caseId); value = store.snapshot().detail;
      assert.equal(store.snapshot().phase, 'ready'); assert.equal(value.id, records[0].caseId);
      if (next === 'contact-no-email') {
        assert.equal(value.email, '未提供'); assert.equal(value.contactName, '王○美');
        assert.equal(value.nationalId, '未提供'); assert.equal(value.address, '未提供');
      } else if (next !== 'contact') {
        for (const key of ['contactName','phone','email','relationship']) assert.equal(value[key], '未提供');
        assert.equal(Object.hasOwn(value, 'guardianId'), false);
      } else assert.equal(value.contactName, '王○美');
    }
    scenario = 'contact'; await store.list();
    assert.equal(store.snapshot().rows[0].contactName, '未提供'); // No list-to-detail inference.
  } finally {
    const closed = new Promise(resolve => server.close(resolve)); server.closeAllConnections(); await closed;
  }
});

test('detail Client keeps only GuardianDto fields; view and preparation adapter share projection', async () => {
  const body = contactRecord('contact'); body.primaryContact.secret = 'do-not-project';
  const client = api.createClient({ cookieFetch: async () => new Response(JSON.stringify(body)) });
  const dto = await client.caseDetail(body.caseId);
  assert.deepEqual(Object.keys(dto.primaryContact).sort(), Object.keys(contact).sort());
  assert.equal(JSON.stringify(dto).includes('do-not-project'), false);
  assert.deepEqual(model.toViewModel(dto), draft.createContractAdapter().detail(body, body.caseId));
});

for (const [relationship, label] of Object.entries({FATHER:'父親',MOTHER:'母親',GRANDPARENT:'祖父母',RELATIVE:'其他親屬',GUARDIAN:'監護人',CAREGIVER:'照顧者',OTHER:'其他'}))
  test('API relationship ' + relationship, () => {
    const body = contactRecord('contact'); body.primaryContact.relationship = relationship;
    assert.equal(model.toViewModel(body).relationship, label);
  });

test('invalid contact metadata degrades to missing without breaking child masking or nullable fields', () => {
  for (const patch of [{guardianId:'bad'}, {revision:-1}, {revision:4294967296}, {isPrimaryContact:false},
    {linkStatus:'REVOKED'}, {relationship:'UNKNOWN'}, {email:42}, {displayName:null}, {phone:['0912000000']}]) {
    const body = contactRecord('contact-no-email'); Object.assign(body.primaryContact, patch);
    const value = model.toViewModel(body);
    assert.equal(value.primaryContactState, 'invalid'); assert.equal(value.contactName, '未提供');
    assert.equal(value.nationalId, '未提供'); assert.equal(value.address, '未提供');
  }
});

test('six-star backend phone remains provided and exact through detail projections',()=>{const body=contactRecord('contact');body.primaryContact.phone='******';const view=model.toViewModel(body);assert.equal(view.primaryContactState,'provided');assert.equal(view.phone,'******');assert.equal(view.guardianId,body.primaryContact.guardianId);assert.equal(view.contactRevision,body.primaryContact.revision);assert.equal(view.relationship,'母親');assert.equal(view.email,'s***@example.invalid');assert.equal(draft.createContractAdapter().detail(body,body.caseId).phone,'******');for(const phone of ['*****','*******','**********',' ******','****** ','invalid'])assert.equal(model.toViewModel({...body,primaryContact:{...body.primaryContact,phone}}).primaryContactState,'invalid');});
