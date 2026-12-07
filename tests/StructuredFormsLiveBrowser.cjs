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

test('teacher invitation keeps explicit Task selection and consumes the formal PNG QR response', () => {
  const js = read('parent-mvp/js/parent-account-workspace.js');
  assert.match(js, /teacherParticipation!=='AGREED'/);
  assert.match(js, /name=taskId\]:checked:not\(:disabled\)/);
  assert.match(js, /teacher-invitation.*method:'POST'.*JSON\.stringify\(\{taskIds\}\)/);
  assert.match(js, /url\.origin!==location\.origin/);
  assert.match(js, /qrCodeDataUrl\.startsWith\('data:image\/png;base64,'\)/);
  assert.match(js, /src="\$\{esc\(invitation\.qrCodeDataUrl\)\}"/);
});

test('teacher invitation snapshots only selected eligible tasks and requires confirmation', async () => {
  const vm = require('node:vm');
  const js = read('parent-mvp/js/parent-account-workspace.js');
  const branch = js.slice(js.indexOf('    const available=context.tasks.filter'), js.indexOf('\n   }catch(e){if(modal.open)', js.indexOf('    const available=context.tasks.filter')));
  const tasks = [
    { taskId: 'A', title: 'First', completed: false },
    { taskId: 'B', title: '<second>', completed: false },
    { taskId: 'C', title: 'Completed', completed: true },
  ];
  const requests = [];
  let checked = [];
  const selection = { querySelectorAll: () => checked.map(value => ({ value })) };
  const titles = { replaceChildren(...items) { this.items = items; } };
  const confirmation = { hidden: true, querySelector: key => key === 'ul' ? titles : { focus() {} } };
  const button = { focus() {} }, error = { hidden: true };
  const edit = { addEventListener(_, fn) { this.click = fn; } };
  const elements = new Map([
    ['[data-invite-selection]', selection], ['[data-invite-confirmation]', confirmation],
    ['[type=submit]', button], ['[role=alert]', error], ['[data-invite-edit]', edit],
  ]);
  const form = { dataset: {}, querySelector: key => elements.get(key), addEventListener(_, fn) { this.submit = fn; } };
  const body = { querySelector: () => form };
  vm.runInNewContext(branch, {
    body, context: { tasks }, esc: x => x,
    currentId: 'fixture', selectedCase: 'fixture', modal: { open: true },
    document: { createElement: () => ({}) },
    api: async (route, options) => {
      requests.push([route, options.method, JSON.parse(options.body)]);
      throw new Error('Synthetic API refusal');
    },
  });
  assert.equal((body.innerHTML.match(/<input\b[^>]*\bchecked\b/g) || []).length, 0);
  assert.match(body.innerHTML, /value="C"\s+disabled/);
  const submit = () => form.submit({ preventDefault() {} });
  await submit();
  assert.equal(error.hidden, false);
  assert.deepEqual(requests, []);
  checked = ['B', 'C', 'not-in-context'];
  await submit();
  assert.equal(confirmation.hidden, false);
  assert.deepEqual(titles.items.map(item => item.textContent), ['<second>']);
  edit.click();
  assert.equal(confirmation.hidden, true);
  assert.deepEqual(requests, []);
  await submit();
  checked = ['A', 'B'];
  await submit();
  assert.deepEqual(requests, [['/api/parent/cases/fixture/teacher-invitation', 'POST', { taskIds: ['B'] }]]);
  assert.equal(confirmation.hidden, true);
  assert.equal(button.disabled, false);
  assert.equal(error.textContent, 'Synthetic API refusal');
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
