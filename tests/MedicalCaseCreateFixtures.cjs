'use strict';
// Test-owned fixtures. The production Host and browser pages never import this file.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { records } = require('./MedicalCaseFixtures.cjs');
const form = Object.freeze({ childName: '測試幼兒', gender: 'male', birthDate: '2021-05-12',
  nationalId: 'A123456789', address: '', contactName: '測試家長', relationship: 'mother', phone: '0912000000', email: '' });
const actor = Object.freeze({ userId: '10000000-0000-4000-8000-000000000001', username: 'synthetic_staff',
  role: 'CASE_MANAGER', permissions: ['case.read'] });
const caseId = records[0].caseId;
const detail = Object.freeze({ ...records[0], primaryContact: {
  guardianId: '20000000-0000-4000-8000-000000000001', isPrimaryContact: true, linkStatus: 'ACTIVE', revision: 0,
  displayName: '測試家長', relationship: 'MOTHER', phone: '0912000000', email: 'test@example.invalid' } });
async function staffHarness({ failure, csrfFailure, pendingPost, createdBody = { ...detail, caseStatus: 'NEW', revision: 0, address: null }, postStatus = 201,
  detailBody = detail, detailFailure, session = actor, prefix = '', location } = {}) {
  const calls = [], redirects = [];
  const protectedArea = { hidden: true, replaceChildren() {} };
  const window = { MedicalApiConfig: { apiBaseUrl: prefix }, addEventListener() {},
    location: { origin: 'https://localhost:7127', search: '?source=api', replace: value => redirects.push(value) } };
  const context = { window, Headers, URL, AbortController, DOMException, setTimeout, clearTimeout,
    CustomEvent: class { constructor(type, options) { this.type = type; this.detail = options?.detail; } },
    document: { querySelectorAll: () => [protectedArea], querySelector: () => null, dispatchEvent() {} },
    fetch: async (url, options = {}) => {
      calls.push({ url, options });
      const route = url.slice(prefix.length);
      let status = 200, body;
      if (route === '/api/auth/me') { status = session ? 200 : 401; body = session || {}; }
      else if (route === '/api/auth/csrf') { status = csrfFailure || 200; body = { requestToken: 'synthetic-csrf' }; }
      else if (route === '/api/cases' && options.method === 'POST') {
        if (pendingPost) await pendingPost;
        if (failure === 'network') throw new Error('synthetic network failure');
        status = failure || postStatus; body = failure ? { code: status === 403 ? 'CSRF_VALIDATION_FAILED' : status === 409 ? 'CONTACT_ALREADY_EXISTS' : 'SYNTHETIC_FAILURE', message: '<untrusted server detail>' } : createdBody;
      } else if (route === '/api/cases/' + caseId) { status = detailFailure || 200; body = detailFailure ? { code: 'SYNTHETIC_FAILURE' } : detailBody; }
      else if (route === '/api/cases?page=1&pageSize=20') { body = [detailBody]; }
      else throw new Error('Unexpected test route: ' + route);
      return new Response(JSON.stringify(body), { status, headers: route === '/api/cases' && options.method === 'POST'
        ? (location === null ? {} : { Location: location || prefix + '/api/cases/' + (body?.caseId || caseId) }) : {} });
    } };
  const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/js');
  for (const file of ['medical-api.js', 'staff-auth.js'])
    vm.runInNewContext(fs.readFileSync(path.join(root, file), 'utf8'), context, { filename: file });
  await new Promise(resolve => setImmediate(resolve));
  return { auth: window.StaffAuth, calls, redirects, context };
}
module.exports = { form, actor, caseId, detail, staffHarness };
