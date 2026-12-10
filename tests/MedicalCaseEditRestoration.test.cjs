'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-edit-api.js'),{contactRecord}=require('./MedicalPrimaryContactFixtures.cjs');
test('edit DTO carries only the fifth-batch masked primary contact projection; PUT never overwrites it',async()=>{
 const record=contactRecord('contact'),contact=structuredClone(record.primaryContact);let received;
 const client=api.createClient({allowCandidateRequests:true,cookieFetch:async(p,o)=>{
  if(o.method==='PUT'){received=JSON.parse(o.body);Object.assign(record,received,{revision:received.revision+1});return Response.json({...record,nationalId:null});}
  return Response.json({...record,primaryContact:{...contact,privateNotes:'NEVER_KEEP'}});
 }});
 const dto=await client.load(record.caseId);assert.deepEqual([dto.primaryContact.contactName,dto.primaryContact.relationship,dto.primaryContact.phone,dto.primaryContact.email],['王○美','母親','0912***000','s***@example.invalid']);
 for(const value of [contact.displayName,contact.phone,contact.email,'NEVER_KEEP'])assert.ok(!JSON.stringify(dto).includes(value));
 await client.save(record.caseId,{...dto,primaryContact:null,phone:null,email:null,priority:'high',caseStatus:'COMPLETED'});
 assert.deepEqual(Object.keys(received).sort(),['address','birthDate','childName','revision','sex']);assert.deepEqual(record.primaryContact,contact);
});
test('null/omitted contact stays missing and supplied optional contact fields survive',async()=>{
 for(const scenario of ['contact-none','omitted','contact-no-email']){
  const record=contactRecord(scenario);if(scenario==='omitted')delete record.primaryContact;
  const dto=await api.createClient({allowCandidateRequests:true,cookieFetch:async()=>Response.json(record)}).load(record.caseId);
  assert.equal(dto.primaryContact.email,'未提供');assert.equal(dto.primaryContact.contactName,scenario==='contact-no-email'?'王○美':'未提供');
 }
});
test('confirmed status change blocks basic PUT with stale revision until explicit read',async()=>{
 const record=contactRecord('contact');let writes=0;
 const flow=api.createFlow({getContext:()=>({caseId:record.caseId,role:'CASE_MANAGER',sessionKey:'session'}),today:()=> '2026-12-10',client:{load:async()=>structuredClone(record),save:async()=>{writes++;return record;}}});
 await flow.load();flow.statusChanged();assert.equal(flow.snapshot().phase,'conflict');await flow.save(record);assert.equal(writes,0);record.revision=12;await flow.load();assert.equal(flow.snapshot().dto.revision,12);assert.equal(flow.snapshot().phase,'ready');
});
