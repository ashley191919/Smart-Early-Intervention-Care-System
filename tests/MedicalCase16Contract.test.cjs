'use strict';
// Consumer-only Mock HTTP. Does not execute C#, JWT authentication, EF or MySQL.
// Reviewed producer: 130d432ecd22c57f953a86dcc1c5ca46ea0ca5e1.
// CaseContracts.cs:5-33; CasesController.cs:26-31;
// CaseGuardianService.cs:29-33,35-116,118-128 (under the API project).
const { test } = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const { once } = require('node:events');
const api = require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');
const draft = require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js');
const { records, legacyRecords } = require('./MedicalCaseFixtures.cjs');
const { form, actor } = require('./MedicalCaseCreateFixtures.cjs');
const logicalOrigin = 'https://case16.invalid';
const guardian = Object.freeze({ guardianId: '30000000-0000-4000-8000-000000000001',
  displayName: '測試家長', phone: '0912000000', email: null, relationship: 'MOTHER',
  isPrimaryContact: true, linkStatus: 'ACTIVE', revision: 7 });

async function withMock(run, failure = 0) {
  const calls = [], rows = legacyRecords.map(row => ({ ...row, primaryContact: null }));
  const details = new Map(rows.map(row => [row.caseId, { ...row, primaryContact: { ...guardian } }]));
  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, logicalOrigin), method = req.method;
    let raw = ''; for await (const chunk of req) raw += chunk;
    const body = raw ? JSON.parse(raw) : undefined;
    calls.push({ path: url.pathname, search: url.search, method, body, authorization: req.headers.authorization });
    const reply = (status, value, headers = {}) => {
      res.writeHead(status, { 'Content-Type': 'application/json', ...headers }); res.end(JSON.stringify(value));
    };
    // No Guardian directory or PUT in this producer. Do not invent an endpoint.
    if (url.pathname === '/api/guardians' || method === 'PUT') return reply(404, {});
    if (failure) return reply(failure, { code: ({401:'UNAUTHENTICATED',403:'FORBIDDEN',404:'GUARDIAN_NOT_FOUND',409:'REVISION_CONFLICT',503:'SERVICE_UNAVAILABLE'})[failure] });
    if (method === 'POST' && url.pathname === '/api/cases') {
      const id = '40000000-0000-4000-8000-' + String(details.size + 1).padStart(12, '0');
      const value = { ...records[0], ...body, caseId: id, caseCode: 'CASE-MOCK-16', caseStatus: 'NEW', revision: 0,
        primaryContact: { ...guardian, ...(body.primaryContact || {}), revision: body.existingPrimaryContact ? 7 : 0 } };
      delete value.existingPrimaryContact;
      rows.push({ ...value, primaryContact: null }); details.set(id, value);
      return reply(201, value, { Location: '/api/cases/' + id });
    }
    if (method === 'GET' && url.pathname === '/api/cases') return reply(200, rows);
    if (method === 'GET' && details.has(url.pathname.split('/')[3])) return reply(200, details.get(url.pathname.split('/')[3]));
    reply(404, {});
  });
  server.listen(0, '127.0.0.1'); await once(server, 'listening');
  const local = 'http://127.0.0.1:' + server.address().port;
  // Synthetic HTTP dependency only. Real requests must continue through StaffAuth.cookieFetch.
  const cookieFetch = (path, options) => fetch(local + path, options);
  const client = draft.createPreparationClient({ source: 'api', origin: logicalOrigin,
    adapter: draft.createContractAdapter(), cookieFetch });
  try { await run({ client, calls, cookieFetch }); }
  finally {
    const closed = new Promise(resolve => server.close(resolve)); server.closeAllConnections(); await closed;
  }
}

for (const mode of ['new', 'existing']) test('16 contract: POST ' + mode + ' contact then fresh GET detail/list uses returned caseId', async () => {
  await withMock(async ({ client, calls }) => {
    const destinations = [], input = { ...form, contactMode: mode,
      ...(mode === 'existing' ? { existingPrimaryContact: { guardianId: guardian.guardianId, revision: 7, relationship: 'mother' } } : {}) };
    const submit = draft.createSubmission({ client, getSession: () => actor, canCreate: () => true,
      navigate: href => destinations.push(href), today: () => '2026-11-30' });
    const result = await submit.submit(input);
    assert.equal(result.ok, true); assert.equal(api.uuid(result.caseId), true);
    assert.deepEqual(destinations, [draft.detailHref(result.caseId)]);
    const post = calls[0]; assert.equal(post.method, 'POST');
    assert.deepEqual(Object.keys(post.body).sort(), ['childName','sex','birthDate','nationalId','address', mode === 'existing' ? 'existingPrimaryContact' : 'primaryContact'].sort());
    assert.equal(post.body.nationalId, form.nationalId); assert.equal(post.body.address, null);
    if (mode === 'existing') assert.deepEqual(post.body.existingPrimaryContact, { guardianId: guardian.guardianId, revision: 7, relationship: 'MOTHER' });
    else assert.equal(post.body.primaryContact.email, null);
    const detail = await client.detail(result.caseId), list = await client.list();
    assert.equal(detail.id, result.caseId); assert.equal(detail.revision, 0);
    assert.equal(detail.contactRevision, mode === 'existing' ? 7 : 0);
    assert.equal(detail.primaryContactState, 'provided'); assert.equal(detail.phone, '0912***000');
    assert.equal(list.some(row => row.caseId === result.caseId), true);
    assert.equal(list[0].nationalId, '未提供'); assert.equal(list[0].address, '未提供');
    assert.equal(calls.at(-1).search, '?page=1&pageSize=20');
    assert.equal(calls.every(call => call.authorization === undefined), true);
  });
});

test('16 contract: nullable detail preserves Case revision separately from Guardian revision', async () => {
  await withMock(async ({ client }) => {
    const value = await client.detail(legacyRecords[0].caseId);
    assert.equal(value.nationalId, '未提供'); assert.equal(value.address, '未提供');
    assert.equal(value.revision, legacyRecords[0].revision); assert.equal(value.contactRevision, guardian.revision);
  });
});

for (const status of [401,403,404,409,503]) test('16 contract: POST HTTP ' + status + ' never navigates or reports saved', async () => {
  await withMock(async ({ client, calls }) => {
    const destinations = [], submit = draft.createSubmission({ client, getSession: () => actor,
      canCreate: () => true, navigate: value => destinations.push(value), today: () => '2026-11-30' });
    const result = await submit.submit({ ...form, contactMode: 'new' });
    assert.equal(result.ok, false); assert.equal(result.status, status); assert.deepEqual(destinations, []);
    assert.equal(result.outcomeUnknown, status === 503);
    assert.equal(calls.length, 1);
    if (status === 503) { await submit.submit(form); assert.equal(calls.length, 1); }
  }, status);
});

test('16 contract: missing Guardian directory stays a visible failure rather than fixture fallback', async () => {
  await withMock(async ({ client, calls }) => {
    await assert.rejects(client.guardians(), error => error.status === 404);
    assert.equal(calls.length, 1); assert.equal(calls[0].path, '/api/guardians');
  });
});

test('16 contract: both modes reject missing/invalid nationalId before any HTTP', async () => {
  await withMock(async ({ client, calls }) => {
    for (const nationalId of [null, '', 'A123456788'])
      for (const mode of ['new','existing'])
        await assert.rejects(client.create({ ...form, nationalId, contactMode: mode,
          existingPrimaryContact: mode === 'existing' ? { guardianId: guardian.guardianId, revision: 7, relationship: 'mother' } : undefined }, '2026-11-30'), error => error.status === 400);
    assert.equal(calls.length, 0);
  });
});
