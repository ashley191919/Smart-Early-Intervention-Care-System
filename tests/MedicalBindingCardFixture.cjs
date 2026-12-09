'use strict';
// Isolated synthetic invitation fixture. No real email, parent, database, or persistent invitation.
const basic=require('./MedicalBasicTabFixture.cjs');
function create(options={}){
 const f=basic.create(options);let binding=options.binding||'UNBOUND',statusCode=options.statusCode||200,issueCode=options.issueCode||200;
 if(options.invalidContact)f.record.primaryContact.phone='invalid';
 if(options.noGuardian){f.record.primaryContact=null;binding='NO_PRIMARY_CONTACT';}
 const respond=f.respond,calls=[];
 f.respond=(pathname,method='GET',headers={})=>{
  calls.push({pathname,method});
  if(pathname==='/api/auth/csrf')return {status:200,body:{requestToken:'synthetic-binding-csrf'}};
  if(pathname.endsWith('/parent-binding-status'))return {status:statusCode,body:statusCode===200?{caseId:f.record.caseId,primaryGuardianId:binding==='NO_PRIMARY_CONTACT'?null:options.mismatch?'30000000-0000-4000-8000-000000000099':f.record.primaryContact?.guardianId||'30000000-0000-4000-8000-000000000001',bindingStatus:binding}:{code:'SYNTHETIC_ERROR'}};
  if(pathname.endsWith('/invitations')){
   if(method!=='POST'||headers['x-earlycare-csrf']!=='synthetic-binding-csrf'||options.role==='MEDICAL_STAFF')return {status:403,body:{}};
   return {status:issueCode,body:issueCode===200?{invitationId:'80000000-0000-4000-8000-000000000001',invitationCode:options.malformed?'bad':'ABCDEF0123456789ABCDEF0123456789',expiresAtUtc:new Date(Date.now()+(options.expiresInMs||3600000)).toISOString()}:{code:'SYNTHETIC_ERROR'}};
  }
  return respond(pathname,method);
 };
 return {...f,calls,setBinding:v=>binding=v,setStatusCode:v=>statusCode=v,setIssueCode:v=>issueCode=v};
}
module.exports={create};
