'use strict';
// Isolated UI fixture only. Never runs Program, issues JWTs or connects to MySQL.
const http = require('node:http');
const { createMedicalCasePreviewServer } = require('./MedicalCasePreviewServer.cjs');
function createAssignmentPreviewServer() {
  const existing = createMedicalCasePreviewServer();
  const fallback = existing.listeners('request')[0];
  return http.createServer((req, res) => {
    const path = new URL(req.url, 'http://isolated.invalid').pathname;
    const ref = new URL(req.headers.referer || 'http://isolated.invalid');
    if (path === '/api/auth/me' && ref.searchParams.get('assignmentRole') === 'medical') {
      res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
      return res.end(JSON.stringify({ userId: '10000000-0000-4000-8000-000000000002', username: '隔離測試評估人員', role: 'MEDICAL_STAFF', permissions: ['case.read'] }));
    }
    fallback(req, res);
  });
}
module.exports = { createAssignmentPreviewServer };
if (require.main === module) {
  const server = createAssignmentPreviewServer();
  server.listen(0, '127.0.0.1', () => console.log('Assignment UI fixture: http://127.0.0.1:' + server.address().port + '/case-detail.html'));
}
