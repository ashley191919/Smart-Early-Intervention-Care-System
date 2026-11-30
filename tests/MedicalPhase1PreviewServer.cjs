'use strict';
// Loopback synthetic HTTP only: no Program, JWT, database, secrets or real people.
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { createMedicalCasePreviewServer } = require('./MedicalCasePreviewServer.cjs');
const { records } = require('./MedicalCaseFixtures.cjs');
const { actor } = require('./MedicalCaseCreateFixtures.cjs');
function createPhase1Server({ status = 0, directoryStatus = 0, role = 'CASE_MANAGER' } = {}) {
  const fallback = createMedicalCasePreviewServer().listeners('request')[0], calls = [];
  const guardians = Array.from({ length: 23 }, (_, i) => ({ guardianId: '30000000-0000-4000-8000-' + String(i + 1).padStart(12, '0'),
    displayName: '虛構聯絡人' + (i + 1), phone: '0912000000', email: null, revision: 7 }));
  const created = new Map();
  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, 'http://fixture.invalid');
    const reply = (status, body, headers = {}) => {
      res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', ...headers });
      res.end(JSON.stringify(body));
    };
    // Test-only logical HTTPS origin lets HTTP layout tests exercise the production source gate.
    // The shipped asset retains location.origin and rejects HTTP deployment.
    if (url.pathname === '/js/medical-case-create-api.js') {
      res.writeHead(200, { 'Content-Type': 'text/javascript; charset=utf-8' });
      return res.end(fs.readFileSync(path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-api.js'), 'utf8')
        .replace('origin: location.origin', 'origin: "https://phase1.invalid"'));
    }
    if (url.pathname.startsWith('/api/')) calls.push({ path: req.url, method: req.method, headers: req.headers });
    if (url.pathname === '/api/auth/me') return reply(200, { ...actor, role });
    if (url.pathname === '/api/auth/csrf') return reply(200, { requestToken: 'synthetic-phase1-csrf' });
    if (url.pathname === '/api/auth/staff-session') {
      let raw = ''; for await (const chunk of req) raw += chunk;
      const input = JSON.parse(raw);
      if (input.organizationCode !== 'OFFLINE_DEMO' || input.username !== 'demo.staff' || input.password !== 'only-synthetic-browser-fixture')
        return reply(401, {});
      return reply(200, { ...actor, role, expiresAt: '2099-01-01T00:00:00Z' });
    }
    if (url.pathname === '/api/guardians') {
      if (role !== 'CASE_MANAGER' || directoryStatus) return reply(directoryStatus || 403, {});
      const page = Number(url.searchParams.get('page') || 1), size = Number(url.searchParams.get('pageSize') || 20);
      return reply(200, guardians.slice((page - 1) * size, page * size));
    }
    if (url.pathname === '/api/cases' && req.method === 'POST') {
      if (req.headers['x-earlycare-csrf'] !== 'synthetic-phase1-csrf') return reply(403, { code: 'CSRF_VALIDATION_FAILED' });
      let raw = ''; for await (const chunk of req) raw += chunk;
      const input = JSON.parse(raw); calls.at(-1).body = input;
      if (role !== 'CASE_MANAGER' || status) return reply(status || 403, { code: ({ 400:'INVALID_INPUT', 401:'UNAUTHENTICATED', 403:'FORBIDDEN', 404:'GUARDIAN_NOT_FOUND', 409:'REVISION_CONFLICT', 503:'SERVICE_UNAVAILABLE' })[status] });
      const selected = input.existingPrimaryContact;
      const contact = selected ? guardians.find(row => row.guardianId === selected.guardianId) : { ...input.primaryContact, guardianId: guardians[0].guardianId, revision: 0 };
      if (!contact) return reply(404, { code: 'GUARDIAN_NOT_FOUND' });
      const caseId = '40000000-0000-4000-8000-' + String(created.size + 1).padStart(12, '0');
      const value = { ...records[0], ...input, caseId, caseStatus: 'NEW', revision: 0,
        primaryContact: { ...contact, relationship: selected?.relationship || input.primaryContact.relationship, isPrimaryContact: true, linkStatus: 'ACTIVE' } };
      delete value.existingPrimaryContact;
      created.set(caseId, value);
      return reply(201, value, { Location: '/api/cases/' + caseId });
    }
    if (url.pathname === '/api/cases' && req.method === 'GET') {
      const page = Number(url.searchParams.get('page') || 1), size = Number(url.searchParams.get('pageSize') || 20);
      return reply(200, [...created.values(), ...records].slice((page - 1) * size, page * size));
    }
    if (created.has(url.pathname.split('/')[3])) return reply(200, created.get(url.pathname.split('/')[3]));
    return fallback(req, res);
  });
  return { server, calls, created };
}
module.exports = { createPhase1Server };
if (require.main === module) {
  const fixture = createPhase1Server();
  fixture.server.listen(0, '127.0.0.1', () => console.log('Synthetic phase1: http://127.0.0.1:' + fixture.server.address().port));
}
