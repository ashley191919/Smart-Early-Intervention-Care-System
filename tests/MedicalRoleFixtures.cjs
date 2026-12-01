'use strict';
const cases = require('../EarlyInterventionCare.Api/wwwroot/js/case-demo-data.js');
const assignments = require('../EarlyInterventionCare.Api/wwwroot/js/case-assignment-demo-data.js');
const organizationId = 'DEMO-HOSPITAL-001';
function createFixture(key = 'manager') {
  const data = assignments();
  const profiles = {
    manager: { id: 'DEMO-MANAGER-001', name: '個案管理師', role: 'CASE_MANAGER', profession: '個案管理師' },
    'doctor-a': { id: data.people[0].id, name: data.people[0].name, role: 'MEDICAL_STAFF', profession: '醫師' },
    'doctor-b': { id: data.people[1].id, name: data.people[1].name, role: 'MEDICAL_STAFF', profession: '醫師' },
    'therapist-a': { id: data.people[2].id, name: data.people[2].name, role: 'MEDICAL_STAFF', profession: data.people[2].specialty },
    'therapist-b': { id: data.people[3].id, name: data.people[3].name, role: 'MEDICAL_STAFF', profession: data.people[3].specialty }
  };
  const initialByCase = Object.fromEntries(cases.map(c => [c.id, []]));
  Object.assign(initialByCase, data.initialByCase, {
    'DEMO-002': [data.people[1].id], 'DEMO-003': [data.people[2].id], 'DEMO-004': [data.people[3].id]
  });
  return { organizationId, actor: { ...(profiles[key] || { id: 'DEMO-UNKNOWN', role: 'UNKNOWN' }), organizationId, active: true, qualified: true },
    cases: cases.map(c => ({ ...c, organizationId })), assignments: initialByCase, people: data.people };
}
module.exports = { createFixture };
