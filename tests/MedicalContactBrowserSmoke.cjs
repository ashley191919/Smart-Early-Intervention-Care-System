'use strict';
// Static smoke checks for the existing v2 entry. The upstream browser
// scenario also requires preview servers outside the selected change set.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const html = fs.readFileSync(path.join(root, 'case-create.html'), 'utf8');

test('create sidebar exposes the dashboard, cases, and current create page', () => {
  assert.match(html, /class="sidebar"/);
  assert.match(html, /<a[^>]+href="staff-dashboard\.html"/);
  assert.match(html, /<a[^>]+href="cases\.html"/);
  assert.match(html, /<a[^>]+href="case-create\.html"[^>]+aria-current="page"/);
  assert.match(html, /src="js\/staff-header\.js"/);
});

test('create page retains both Guardian modes and the paginated picker', () => {
  assert.match(html, /name="contactMode" value="new"/);
  assert.match(html, /name="contactMode" value="existing"/);
  for (const id of ['contacts-previous', 'contacts-next', 'contact-page-number']) {
    assert.ok(html.includes('id="' + id + '"'));
  }
});
