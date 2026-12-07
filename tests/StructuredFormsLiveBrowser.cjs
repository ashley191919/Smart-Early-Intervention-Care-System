'use strict';
// Offline contract subset of the upstream live-browser scenarios.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const read = name => fs.readFileSync(path.join(root, name), 'utf8');

test('questionnaire workspace shell includes versioned assets and matching role navigation targets', () => {
  const html = read('structured-questionnaire.html');
  const js = read('js/structured-questionnaire.js');
  for (const match of html.matchAll(/(?:src|href)="\/([^"?#]+\.(?:js|css))(?:\?[^"]+)?"/g)) {
    assert.ok(fs.existsSync(path.join(root, match[1])), match[1]);
  }
  assert.match(html, /structured-questionnaire\.css\?v=20261206-/);
  for (const id of ['workspace-label', 'identity-workspace', 'identity-role', 'sidebar-caption']) {
    assert.ok(html.includes('id="' + id + '"'));
  }
  assert.match(js, /data-workspace-page/);
  assert.match(read('css/structured-questionnaire.css'), /\.questionnaire-sidebar/);
});

test('teacher deep links execute only after the scoped Session task loads', () => {
  const js = read('js/teacher-workspace.js');
  const load = js.slice(js.indexOf('async function loadAssignedTask()'));
  const verified = load.indexOf('if(!response.ok)');
  const linked = load.indexOf('const requestedPage');
  assert.match(load, /teacherApiBase\+'\/task'.*credentials:'same-origin'/);
  assert.ok(verified >= 0 && linked > verified);
  assert.match(load, /requestedPage==='help'\)navigate\('help'\)/);
  assert.match(load, /requestedPage==='tasks'\)navigate\('tasks'\)/);
  assert.match(read('teacher-workspace.html'), /id="teacher-questionnaire-list"/);
});

test('an agreed parent creates an invitation without sending task IDs and sees the existing result', async () => {
  const js = read('parent-mvp/js/parent-account-workspace.js');
  const from = js.indexOf("  if(event.target.closest('[data-action=\"teacher-invite\"]')");
  const to = js.indexOf('  const fillButton=', from);
  assert.ok(from >= 0 && to > from);
  for (const [participation, tasks, shouldIssue] of [
    ['AGREED', [{ completed: false }, { completed: true }], true],
    ['DECLINED', [{ completed: false }], false],
    ['AGREED', [{ completed: true }], false],
  ]) {
    const calls = [];
    const listeners = {};
    let copied;
    const body = { innerHTML: '', querySelector: key => key === '#copy-teacher-link'
      ? { addEventListener: (_event, fn) => { listeners.copy = fn; } }
      : {} };
    const url = 'https://localhost/?role=teacher#invite=T-SYNTHETIC';
    await require('node:vm').runInNewContext('(async()=>{' + js.slice(from, to) + '})()', {
      event: { target: { closest: () => true } }, loaded: true, teacherInvitePending: false,
      closeAccountDialog: async () => true, currentId: 'fixture', modal: { open: true },
      dialog() {}, document: { querySelector: () => body }, esc: value => value, URL,
      location: { origin: 'https://localhost' },
      navigator: { clipboard: { writeText: async value => { copied = value; } } },
      api: async (route, options) => {
        calls.push({ route, method: options?.method, hasBody: options?.body !== undefined });
        return options ? { invitationUrl: url, qrCodeDataUrl: 'data:image/png;base64,AA==',
          authorizationCode: 'T-SYNTHETIC' } : { teacherParticipation: participation, tasks };
      },
    });
    const endpoint = '/api/parent/cases/fixture/teacher-invitation';
    assert.deepEqual(calls, [{ route: endpoint, method: undefined, hasBody: false },
      ...(shouldIssue ? [{ route: endpoint, method: 'POST', hasBody: false }] : [])]);
    assert.doesNotMatch(body.innerHTML, /checkbox|data-invite-selection/);
    if (shouldIssue) {
      assert.match(body.innerHTML, /T-SYNTHETIC/);
      assert.match(body.innerHTML, /data:image\/png;base64,AA==/);
      await listeners.copy();
      assert.equal(copied, url);
    } else {
      assert.equal(body.innerHTML.includes('review-consent'), participation === 'DECLINED');
    }
  }
});

test('structured teacher receipt preserves the formal route after refresh', () => {
  const js = read('js/structured-questionnaire.js');
  const start = js.indexOf(' function showReceipt(');
  const end = js.indexOf('\n try{', start);
  const taskId = '40000000-0000-4000-8000-000000000001';
  const versionId = '30000000-0000-4000-8000-000000000001';
  const receipt = { responseId: '60000000-0000-4000-8000-000000000001', taskId,
    questionnaireVersionId: versionId, submittedAtUtc: '2026-12-06T09:00:00Z' };
  for (const [role, mode] of [['teacher', 'parent-authorized'], ['teacher', null], ['parent', null]]) {
    let href;
    const params = new URLSearchParams(mode ? { mode } : {});
    require('node:vm').runInNewContext(js.slice(start, end) + '\nshowReceipt(receipt);', {
      URLSearchParams, taskId, role, params, teacher: role === 'teacher', uuid: value => typeof value === 'string',
      definition: { questionnaireVersionId: versionId }, submitted: false, pending: null,
      history: { replaceState(_a, _b, url) { href = url; } }, form: {}, $: () => ({}), receipt,
    });
    const query = new URL(href, 'https://localhost').searchParams;
    assert.equal(query.get('mode'), mode);
    assert.equal(query.get('submitted'), 'true');
    assert.equal(query.get('taskId'), taskId);
  }
});

test('dirty structured navigation prompts and uses the existing draft save action', () => {
  const js = read('js/structured-questionnaire.js');
  const start = js.indexOf(' function remindBeforeLeaving()');
  const end = js.indexOf(" $('save').addEventListener", start);
  const handlers = {};
  let dirty = false, saves = 0;
  const dialog = { open: false, showModal() { this.open = true; }, close() { this.open = false; } };
  const save = { disabled: false, click() { saves++; } };
  const controls = { 'unsaved-questionnaire': dialog, 'unsaved-message': {}, save };
  for (const id of ['unsaved-continue', 'unsaved-save']) {
    controls[id] = { addEventListener(_event, handler) { handlers[id] = handler; } };
  }
  require('node:vm').runInNewContext(js.slice(start, end), {
    $: id => controls[id], input: () => ({ dirty }), baseline: '{"dirty":false}', form: { hidden: false },
    isTemplate: false, submitted: false, busy: false, pending: null,
    document: { querySelector: () => ({ addEventListener(_event, handler) { handlers.navigate = handler; } }) },
  });
  const navigate = () => {
    let prevented = false;
    handlers.navigate({ target: { closest: () => true }, preventDefault() { prevented = true; }, stopPropagation() {} });
    return prevented;
  };
  assert.equal(navigate(), false);
  dirty = true;
  assert.equal(navigate(), true);
  assert.equal(dialog.open, true);
  assert.equal(saves, 0);
  handlers['unsaved-continue']();
  assert.equal(dialog.open, false);
  assert.equal(navigate(), true);
  handlers['unsaved-save']();
  assert.equal(dialog.open, false);
  assert.equal(saves, 1);
});
