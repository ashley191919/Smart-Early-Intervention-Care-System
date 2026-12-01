'use strict';
// Synthetic detail responses matching GuardianDto at producer 130d432; test-only.
const { records } = require('./MedicalCaseFixtures.cjs');
const contact = Object.freeze({ guardianId: '30000000-0000-4000-8000-000000000001',
  displayName: '王測美', phone: '0912000000', email: 'synthetic@example.invalid',
  relationship: 'MOTHER', isPrimaryContact: true, linkStatus: 'ACTIVE', revision: 9 });
function contactRecord(scenario, child = records[0]) {
  const value = { ...child, revision: 7, primaryContact: { ...contact } };
  if (scenario === 'contact-no-email') {
    value.primaryContact.email = null; value.nationalId = null; value.address = null;
  }
  if (scenario === 'contact-none') value.primaryContact = null;
  if (scenario === 'contact-invalid') value.primaryContact.phone = 'invalid';
  if (scenario === 'contact-long') {
    value.primaryContact.displayName = '測'.repeat(100);
    value.primaryContact.email = 's'.repeat(64) + '@' + 'e'.repeat(63) + '.' + 'x'.repeat(63) + '.invalid';
  }
  return value;
}
module.exports = { contact, contactRecord };
