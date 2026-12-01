'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { actor } = require('./MedicalCaseCreateFixtures.cjs');
const api = require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');
const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/js');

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
