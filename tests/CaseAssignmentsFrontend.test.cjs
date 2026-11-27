'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { createStore } = require('../EarlyInterventionCare.Api/wwwroot/js/case-assignment-model.js');
const fixture = require('../EarlyInterventionCare.Api/wwwroot/js/case-assignment-demo-data.js');
const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const make = (options = {}) => createStore({ mode: 'demo', getRole: () => 'CASE_MANAGER', ...fixture(), ...options });
const ids = fixture().people.map(person => person.id);
test('two detail pages link four tabs and the existing shared tab switching mechanism', () => {
  for (const file of ['case-detail.html', 'case-detail-empty.html']) {
    const html = read(file);
    assert.equal([...html.matchAll(/role="tab"/g)].length, 4);
    for (const id of ['basic', 'tracking', 'forms', 'assignments']) {
      assert.match(html, new RegExp('aria-controls="detail-panel-' + id + '"'));
      assert.match(html, new RegExp('id="detail-panel-' + id + '"'));
    }
    assert.match(html, /目前尚未分配評估人員/);
    assert.match(html, /確定要解除此人員與個案的評估分配嗎？/);
  }
  assert.match(read('js/case-detail.js'), /tabs\.length/);
});
test('assigned checkboxes, multiple selection and duplicate prevention', () => {
  const store = make(), edit = store.begin('DEMO-001');
  assert.equal(edit.options().filter(person => person.selected).length, 3);
  edit.select(ids[1], true); edit.select(ids[1], true); edit.select(ids[4], true);
  edit.save(); assert.deepEqual(store.stats('DEMO-001'), { total: 5, doctors: 2, therapists: 3 });
});
test('name/specialty search preserves selection even when filtered out', () => {
  const edit = make().begin('DEMO-024'); edit.select(ids[0], true);
  assert.deepEqual(edit.options('語言').map(person => person.id), [ids[3]]);
  edit.select(ids[3], true);
  assert.equal(edit.options('王')[0].selected, true); assert.equal(edit.count(), 2);
  assert.equal(edit.options('沒有此人').length, 0);
});
test('cancel does not commit any edits', () => {
  const store = make(), before = store.rows('DEMO-001'), edit = store.begin('DEMO-001');
  edit.select(ids[0], false); edit.select(ids[1], true); edit.cancel();
  assert.deepEqual(store.rows('DEMO-001'), before);
  assert.throws(() => edit.save(), /EDIT_CLOSED/);
});
test('unchecking existing staff requires confirmation before the whole replacement saves', () => {
  const store = make(), edit = store.begin('DEMO-001');
  edit.select(ids[0], false); edit.select(ids[1], true);
  assert.throws(() => edit.save(), /REMOVAL_CONFIRMATION_REQUIRED/);
  assert.deepEqual(store.stats('DEMO-001'), { total: 3, doctors: 1, therapists: 2 });
  edit.save({ confirmRemoval: true });
  assert.ok(store.rows('DEMO-001').some(person => person.id === ids[1]));
  assert.ok(!store.rows('DEMO-001').some(person => person.id === ids[0]));
});
test('direct removal requires confirmation, updates counts, retains directory and Case', () => {
  const store = make();
  assert.throws(() => store.remove('DEMO-001', ids[0]), /REMOVAL_CONFIRMATION_REQUIRED/);
  store.remove('DEMO-001', ids[0], { confirmed: true });
  assert.deepEqual(store.stats('DEMO-001'), { total: 2, doctors: 0, therapists: 2 });
  assert.equal(store.begin('DEMO-001').options('王').length, 1);
});
test('zero assigned staff, removal of all staff and totals', () => {
  const store = make(); assert.deepEqual(store.rows('DEMO-024'), []);
  const edit = store.begin('DEMO-001'); ids.forEach(id => edit.select(id, false)); edit.save({ confirmRemoval: true });
  assert.deepEqual(store.stats('DEMO-001'), { total: 0, doctors: 0, therapists: 0 });
});
test('assigning Case A does not affect B and returned values cannot modify stored state', () => {
  const store = make(), edit = store.begin('DEMO-024'); edit.select(ids[1], true); edit.save();
  assert.equal(store.rows('DEMO-001').length, 3);
  const copy = store.rows('DEMO-024'); copy[0].name = 'forged'; copy.pop();
  assert.equal(store.rows('DEMO-024')[0].name, '李醫師');
  assert.throws(() => store.begin('DEMO-UNKNOWN'), /UNKNOWN_DEMO_CASE/);
});
test('reload seed, different Store instances and fixture objects are independent', () => {
  const first = make(), edit = first.begin('DEMO-024'); edit.select(ids[0], true); edit.save();
  assert.equal(make().rows('DEMO-024').length, 0);
  assert.equal(fixture().initialByCase['DEMO-024'].length, 0);
});
for (const role of ['MEDICAL_STAFF', 'DOCTOR', 'THERAPIST', 'PARENT', 'ADMIN', undefined])
  test('non-manager cannot instantiate Demo assignments: ' + role, () => assert.throws(() => make({ getRole: () => role }), /ASSIGNMENT_UNAVAILABLE/));
test('role revocation blocks an already-open edit and all reads', () => {
  let role = 'CASE_MANAGER'; const store = make({ getRole: () => role }), edit = store.begin('DEMO-001');
  role = 'MEDICAL_STAFF';
  assert.throws(() => edit.save({ confirmRemoval: true }), /ASSIGNMENT_UNAVAILABLE/);
  assert.throws(() => store.rows('DEMO-001'), /ASSIGNMENT_UNAVAILABLE/);
});
for (const mode of ['api', undefined])
  test('API/unknown mode cannot instantiate fixture Store: ' + mode, () => assert.throws(() => make({ mode }), /ASSIGNMENT_UNAVAILABLE/));
test('unknown staff and duplicate directory IDs fail closed', () => {
  assert.throws(() => make().begin('DEMO-001').select('forged', true), /UNKNOWN_PERSON/);
  const data = fixture(); data.people.push(data.people[0]);
  assert.throws(() => make(data), /INVALID_DIRECTORY/);
});
test('API/invalid mode executes no fixture loads or DOM access', () => {
  for (const route of [{ mode: 'api' }, { mode: 'demo', invalid: true }, undefined])
    vm.runInNewContext(read('js/case-assignments.js'), { window: { MedicalCaseMode: route }, document: new Proxy({}, { get() { throw new Error('unexpected DOM/fixture access'); } }) });
});
test('new assignment code cannot write through HTTP or browser persistence', () => {
  for (const file of ['case-assignment-model', 'case-assignment-demo-data', 'case-assignments'])
    assert.doesNotMatch(read('js/' + file + '.js'), /fetch\(|cookieFetch|localStorage|sessionStorage|indexedDB|XMLHttpRequest|SharedDemo/);
  assert.match(read('js/medical-case-detail.js'), /目前無法使用此功能/);
  assert.match(read('js/case-assignments.js'), /getRole\(\) === "CASE_MANAGER"/);
});
test('saving does not mutate fixture inputs or directory records', () => {
  const seed = fixture(), before = structuredClone(seed), store = make(seed);
  const edit = store.begin('DEMO-024'); edit.select(ids[0], true); edit.save();
  assert.deepEqual(seed, before);
});
