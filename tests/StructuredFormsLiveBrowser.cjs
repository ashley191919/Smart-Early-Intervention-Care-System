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
  assert.match(html, /structured-questionnaire\.css\?v=20261202-workspace-shell/);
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
  assert.match(load, /requestedPage==='tasks'.*task-heading.*scrollIntoView/);
  assert.match(read('teacher-workspace.html'), /id="task-heading"/);
});

test('teacher invitation keeps explicit Task selection and consumes the formal PNG QR response', () => {
  const js = read('parent-mvp/js/parent-account-workspace.js');
  assert.match(js, /teacherParticipation!=='AGREED'/);
  assert.match(js, /name=taskId\]:checked/);
  assert.match(js, /teacher-invitation.*method:'POST'.*JSON\.stringify\(\{taskIds\}\)/);
  assert.match(js, /url\.origin!==location\.origin/);
  assert.match(js, /qrCodeDataUrl\.startsWith\('data:image\/png;base64,'\)/);
  assert.match(js, /src="\$\{esc\(invitation\.qrCodeDataUrl\)\}"/);
});
