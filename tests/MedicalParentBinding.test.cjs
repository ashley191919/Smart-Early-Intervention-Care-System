'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const binding = require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-binding.js');
const now = Date.parse('2026-12-01T00:00:00Z');
// Internal presentation fixture only: deliberately not a proposed backend response.
const ready = () => ({ source: 'api', phase: 'ready', authorized: true, caseId: 'synthetic-child-a',
  bindingStatus: 'UNBOUND', invitation: { caseId: 'synthetic-child-a', status: 'ACTIVE', code: 'SYNTHETIC-ONLY', expiresAt: '2026-12-02T00:00:00Z' } });
test('unsupported contract neither infers binding nor enables generation', () => {
  assert.deepEqual(binding.present(), { status: '暫時無法查詢', message: '待後端功能整合', code: null, expires: null, canGenerate: false });
  assert.equal(binding.present({ phase: 'loading' }).status, '查詢中');
  for (const state of [{}, ready(), { ...ready(), source: 'demo' }, { ...ready(), authorized: false }])
    assert.equal(binding.present(state, now).canGenerate, false);
});
test('binding and code states require authorized API data scoped to this child', () => {
  for (const [status, label] of [['BOUND', '已綁定'], ['UNBOUND', '尚未綁定'], ['unknown', '暫時無法查詢']])
    assert.equal(binding.present({ ...ready(), bindingStatus: status }, now).status, label);
  assert.equal(binding.present({ ...ready(), invitation: null }, now).message, '尚未產生邀請碼。');
  const value = ready(); value.invitation.code = null;
  assert.match(binding.present(value, now).message, /僅提供一次/);
  value.invitation.expiresAt = '2026-11-30T00:00:00Z';
  assert.match(binding.present(value, now).message, /已過期/);
  assert.equal(binding.present(value, now).code, null);
  value.invitation.expiresAt = null;
  assert.equal(binding.present(value, now).expires, null);
});
test('copy rejects absent, stale, expired, cross-case, Demo and unauthorized codes', async () => {
  const rejected = [null, '', ' ', 'bad\ncode', 123, 'x'.repeat(513)].map(code => {
    const state = ready(); state.invitation.code = code; return state;
  });
  for (const patch of [{ source: 'demo' }, { authorized: false }, { phase: 'loading' }, { phase: 'error' }, { caseId: 'synthetic-child-b' }])
    rejected.push({ ...ready(), ...patch });
  for (const patch of [{ status: 'EXPIRED' }, { status: 'REVOKED' }, { status: 'USED' }, { expiresAt: 'invalid' }, { expiresAt: '2026-12-01T00:00:00Z' }]) {
    const state = ready(); Object.assign(state.invitation, patch); rejected.push(state);
  }
  let copies = [];
  const clipboard = { writeText: async code => copies.push(code) };
  for (const state of rejected) await binding.copyCode(() => state, clipboard, () => now);
  assert.deepEqual(copies, []);
  let state = ready();
  assert.equal(await binding.copyCode(() => state, clipboard, () => now), '邀請碼已複製。');
  state = { ...state, authorized: false };
  await binding.copyCode(() => state, clipboard, () => now);
  assert.deepEqual(copies, ['SYNTHETIC-ONLY']);
  assert.match(await binding.copyCode(ready, null, () => now), /無法使用複製/);
  assert.match(await binding.copyCode(ready, { writeText: async () => { throw Error('denied'); } }, () => now), /複製失敗/);
});
test('errors do not expose server details or imply unbound', () => {
  for (const [status, pattern] of [[401, /重新登入/], [403, /權限/], [404, /返回個案管理/], [409, /重新查詢/], [500, /稍後再試/], [0, /稍後再試/]]) {
    const value = binding.present({ ...ready(), phase: 'error', errorStatus: status, error: 'SECRET' }, now);
    assert.match(value.message, pattern); assert.equal(value.code, null);
    assert.equal(value.status, '暫時無法查詢'); assert.equal(value.canGenerate, false);
  }
});
test('real page wiring preserves two cards; module has no transport or storage', () => {
  const read = file => fs.readFileSync(path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot', file), 'utf8');
  const html = read('case-detail.html');
  for (const title of ['兒童基本資料', '家長／主要聯絡人', '總覽', '追蹤紀錄', '表單紀錄', '評估人員分配', '編輯個案', '指派表單']) assert.ok(html.includes(title));
  assert.ok(html.indexOf('id="parent-binding-slot"') > html.indexOf('id="detail-contact-title"'));
  assert.match(read('js/case-detail.js'), /MedicalParentBinding.mount\(bindingSlot\)/);
  assert.match(read('js/medical-case-detail.js'), /MedicalParentBinding\?\.mount\(panels\[0\]\)/);
  assert.doesNotMatch(read('js/medical-case-detail.js'), /loadTasks|MedicalTaskView\.mount|completion/i);
  assert.match(read('case-detail-empty.html'), /id="parent-binding-slot"/);
  assert.doesNotMatch(read('js/medical-parent-binding.js'), /fetch\(|XMLHttpRequest|localStorage|sessionStorage|\/api\//);
});

test('response detail has no Word export or enabled Excel control', () => {
  const html = fs.readFileSync(path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/response-detail.html'), 'utf8');
  assert.doesNotMatch(html, /\bWord\b/i);
  for (const button of html.matchAll(/<button\b([^>]*)>[^<]*Excel[^<]*<\/button>/gi)) {
    assert.match(button[1], /\bdisabled\b/);
  }
});

test('the binding card mounts with both invitation actions disabled', () => {
  const doc = {
    createElement(tag) {
      return { tag, children: [], append(...children) { this.children.push(...children); }, setAttribute() {} };
    }
  };
  const container = doc.createElement('div');
  container.ownerDocument = doc;
  const card = binding.mount(container);
  const buttons = card.children.find(child => child.className === 'parent-binding-actions').children;
  assert.equal(container.children[0], card);
  assert.equal(buttons.length, 2);
  assert.ok(buttons.every(button => button.type === 'button' && button.disabled === true));
});

test('a Guardian refresh failure discards the old selection and relationship', async () => {
  const { createStore } = require('../EarlyInterventionCare.Api/wwwroot/js/medical-contact-selection.js');
  for (const status of [401, 403, 404, 409]) {
    let failure = false;
    const store = createStore({
      canSelect: () => true,
      loadPage: async () => {
        if (failure) throw { status };
        return [{ guardianId: 'synthetic-guardian', revision: 0 }];
      }
    });
    store.mode('existing');
    await store.load();
    store.choose('synthetic-guardian');
    store.relationship('OTHER');
    assert.equal(store.input().existingPrimaryContact.revision, 0);
    failure = true;
    await store.load();
    assert.equal(store.snapshot().phase, 'error');
    assert.equal(store.snapshot().relationship, '');
    assert.deepEqual(store.snapshot().rows, []);
    assert.equal(store.input().existingPrimaryContact, null);
  }
});
