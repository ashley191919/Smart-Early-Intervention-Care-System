'use strict';
// Isolated HTTP/consumer checks only; no production Host, credentials or database.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { once } = require('node:events');
const api = require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');
const model = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-model.js');
const { records, legacyRecords } = require('./MedicalCaseFixtures.cjs');
const { createMedicalCasePreviewServer } = require('./MedicalCasePreviewServer.cjs');

test('masked legacy synthetic phone keeps the validated primary guardian identifier', () => {
  const guardianId = '16000000-0000-4000-8000-000000000113';
  const contact = { guardianId, isPrimaryContact: true, linkStatus: 'ACTIVE', revision: 3,
    displayName: '林○君', relationship: 'MOTHER', phone: '0000******', email: null };
  assert.equal(model.primaryContactView({ primaryContact: contact }).guardianId, guardianId);
  assert.equal(model.primaryContactView({ primaryContact: { ...contact, phone: '0000unsafe' } }).guardianId, undefined);
});

test('isolated HTTP mixed legacy page and detail survive null-to-normal navigation without changing raw data', async () => {
  const server = createMedicalCasePreviewServer();
  server.listen(0, '127.0.0.1'); await once(server, 'listening');
  const origin = 'http://127.0.0.1:' + server.address().port;
  try {
    const cookieFetch = url => fetch(origin + url, { headers: { Referer: origin + '/cases.html?source=api&scenario=legacy-fields' } });
    const response = await cookieFetch('/api/cases');
    assert.deepEqual(await response.json(), legacyRecords);
    const store = model.createStore(model.createApiAdapter(api.createClient({ cookieFetch })));
    await store.list();
    assert.equal(store.snapshot().phase, 'ready'); assert.equal(store.snapshot().rows.length, 3);
    for (const record of [legacyRecords[0], records[1], legacyRecords[2], legacyRecords[0]]) {
      await store.detail(record.caseId);
      const state = store.snapshot(); assert.equal(state.phase, 'ready'); assert.equal(state.detail.id, record.caseId);
      assert.equal(state.detail.nationalId, record.nationalId === null ? '未提供' : 'A12*******');
      assert.equal(state.detail.address, record.address === null ? '未提供' : '新北市○○區○○路');
      assert.equal(state.detail.revision, record.revision);
    }
    assert.deepEqual(await (await fetch(origin + '/api/cases')).json(), records);
  } finally {
    const closed = new Promise((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
    server.closeAllConnections(); await closed;
  }
});

test('API case edit entry keeps the unconnected form hidden and never substitutes a Demo identity', () => {
  const script = fs.readFileSync(path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/js/case-edit.js'), 'utf8');
  const form = { hidden: true }, feedback = { hidden: true, classList: { add() {} } }, back = {};
  const elements = { 'case-edit-form': form, 'case-edit-load-feedback': feedback, 'edit-back-link': back };
  vm.runInNewContext(script, { URLSearchParams,
    window: { location: { search: '?source=api&caseId=' + legacyRecords[0].caseId } },
    document: { getElementById(id) { assert.ok(Object.hasOwn(elements, id), 'must stop before populating fields'); return elements[id]; } }
  });
  assert.equal(form.hidden, true); assert.equal(feedback.hidden, false);
  assert.equal(back.textContent, '← 返回個案管理');
});
