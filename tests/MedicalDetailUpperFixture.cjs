'use strict';
// Read-only synthetic contract fixture; never a production identity, seed or completion calculator.
const {contactRecord}=require('./MedicalPrimaryContactFixtures.cjs'),base=require('./MedicalTaskFixtures.cjs').tasks;
function create(options={}){
 const record=contactRecord('contact');record.caseStatus=options.status||'WAITING_FORM';
 if(options.long){record.childName='歐'+'長'.repeat(70)+'安';record.caseCode='CASE-'+'LONG-IDENTIFIER-'.repeat(25);}
 const permissions=['case.read','questionnaire.task.read',...(options.assign===false?[]:['form.assign'])];
 const current={assignmentRound:2,assignmentsConfirmedAtUtc:null,revision:record.revision,caseStatus:record.caseStatus,requiredTaskCount:2,requiredSubmittedCount:1,allRequiredSubmitted:false};
 const completion={caseId:record.caseId,totalTaskCount:4,requiredTaskCount:4,requiredSubmittedCount:2,requiredPendingCount:1,requiredInProgressCount:0,allRequiredSubmitted:false,currentRound:current};
 if(options.round==='missing')delete completion.currentRound;
 if(options.round==='null')completion.currentRound=null;
 if(options.round==='zero')Object.assign(current,{assignmentRound:null,requiredTaskCount:0,requiredSubmittedCount:0});
 const tasks=[{...base[0],assignmentRound:2},{...base[1],assignmentRound:2,taskStatus:'SUBMITTED',submittedAtUtc:'2026-12-08T00:00:00Z'}, {...base[2],assignmentRound:1},{...base[3],assignmentRound:2,isRequired:true}];
 function respond(pathname,method='GET'){
  if(method!=='GET')return {status:503,body:{code:'READ_ONLY_ACCEPTANCE_FIXTURE'}};
  if(pathname==='/api/auth/me')return {status:200,body:{userId:'30000000-0000-4000-8000-000000000001',username:'synthetic-acceptance-only',role:options.role||'CASE_MANAGER',permissions}};
  if(pathname==='/api/cases/'+record.caseId)return {status:200,body:record};
  if(pathname.endsWith('/parent-binding-status'))return {status:200,body:{caseId:record.caseId,primaryGuardianId:record.primaryContact.guardianId,bindingStatus:'BOUND'}};
  if(pathname.endsWith('/tasks/completion'))return {status:options.round==='error'?404:200,body:options.round==='error'?{}:completion};
  if(pathname.endsWith('/tasks'))return {status:200,body:tasks};
  if(pathname.endsWith('/questionnaire-versions'))return {status:200,body:[]};
  return {status:503,body:{code:'NOT_PROVIDED_BY_ACCEPTANCE_FIXTURE'}};
 }
 return {record,current,completion,tasks,permissions,respond};
}
module.exports={create};
