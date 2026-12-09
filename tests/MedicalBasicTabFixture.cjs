'use strict';
// Read-only synthetic basic-tab fixture. No production credentials, seed, database or writes.
const upper=require('./MedicalDetailUpperFixture.cjs'),{contactRecord}=require('./MedicalPrimaryContactFixtures.cjs');
function create(options={}){
 const f=upper.create(options),source=contactRecord(options.contact||'contact');
 f.record.birthDate='2020-05-12';f.record.primaryContact=source.primaryContact;
 if(options.contact==='omitted')delete f.record.primaryContact;
 if(options.contact==='contact-no-email'){f.record.nationalId=null;f.record.address=null;}
 if(options.long)f.record.primaryContact=contactRecord('contact-long').primaryContact;
 if(options.edit!==false)f.permissions.push('case.update');
 const respond=f.respond;
 f.respond=(pathname,method='GET')=>pathname.endsWith('/parent-binding-status')&&method==='GET'?{status:200,body:{caseId:f.record.caseId,primaryGuardianId:f.record.primaryContact?.guardianId??null,bindingStatus:f.record.primaryContact?'BOUND':'NO_PRIMARY_CONTACT'}}:respond(pathname,method);
 return f;
}
module.exports={create};
