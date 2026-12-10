'use strict';
// Browser-owned synthetic fixture. No API Host, shared database, real users or production grants.
const fs=require('node:fs/promises'),path=require('node:path');
const {contactRecord}=require('./MedicalPrimaryContactFixtures.cjs');
const baseTasks=require('./MedicalTaskFixtures.cjs').tasks;
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://medical-final.invalid';
const all=['case.read','case.status_history.read','questionnaire.task.read','case.assignment.read','case.assignment.manage','form.assign','questionnaire.result.read','form.export'];
async function setup(browser,viewport,permissions=all){
 const context=await browser.newContext({viewport}),page=await context.newPage();let record=contactRecord('contact'),revision=0,history=[],status=0,sequence=0;
 const calls=[],errors=[];page.on('pageerror',e=>errors.push(e.message));
 const people=Array.from({length:21},(_,i)=>({userId:'90000000-0000-4000-8000-'+String(i+1).padStart(12,'0'),displayName:'合成人員'+String(i+1).padStart(2,'0'),professionalType:i%2?'THERAPIST':'DOCTOR',specialty:i%2?'語言評估':'兒童發展'}));
 const guid=()=> '80000000-0000-4000-8000-'+String(++sequence).padStart(12,'0'),actor='30000000-0000-4000-8000-000000000001',utc='2026-12-08T00:00:00Z';
 let round=2,confirmed=null,roundFailure=0;record.revision=7;record.caseStatus='WAITING_FORM';
 const tasks=[{...baseTasks[0],assignmentRound:2,questionnaireTitle:'當輪家長問卷'},
  {...baseTasks[1],assignmentRound:2,taskStatus:'SUBMITTED',submittedAtUtc:utc,questionnaireTitle:'當輪教師問卷'},
  {...baseTasks[2],assignmentRound:1,questionnaireTitle:'歷史家長問卷'}];
 const caseHistory=[];
 const current=()=>{const required=tasks.filter(t=>t.assignmentRound===round&&t.isRequired&&t.taskStatus!=='CANCELLED'),submitted=required.filter(t=>t.taskStatus==='SUBMITTED').length;return {assignmentRound:round,assignmentsConfirmedAtUtc:confirmed,revision:record.revision,caseStatus:record.caseStatus,requiredTaskCount:required.length,requiredSubmittedCount:submitted,allRequiredSubmitted:!!confirmed&&required.length>0&&submitted===required.length};};
 const evaluate=()=>{if(record.caseStatus==='WAITING_FORM'&&current().allRequiredSubmitted){record.caseStatus='FORM_COMPLETED';caseHistory.push({historyId:guid(),caseId:record.caseId,oldStatus:'WAITING_FORM',newStatus:'FORM_COMPLETED',changedAtUtc:utc,triggerSource:'QUESTIONNAIRE_COMPLETION',reason:null});}};
 const completion=()=>({caseId:record.caseId,totalTaskCount:tasks.length,requiredTaskCount:tasks.filter(t=>t.isRequired).length,requiredSubmittedCount:tasks.filter(t=>t.isRequired&&t.taskStatus==='SUBMITTED').length,requiredPendingCount:tasks.filter(t=>t.isRequired&&t.taskStatus==='PENDING').length,requiredInProgressCount:0,allRequiredSubmitted:false,currentRound:current()});
 const data=()=>({caseId:record.caseId,revision,current:history.filter(h=>!h.revokedAtUtc),history});
 await page.route('**/*',async route=>{
  const req=route.request(),u=new URL(req.url()),p=u.pathname,method=req.method(),body=req.postDataJSON();if(u.origin!==origin)return route.abort();
  const json=(v,s=200,headers={})=>route.fulfill({status:s,headers:{'Content-Type':'application/json',...headers},body:JSON.stringify(v)});
  if(p.startsWith('/api/')){
   calls.push({p,method,body,query:Object.fromEntries(u.searchParams),headers:req.headers()});
   if(p==='/api/auth/me')return json({userId:actor,username:'隔離人員',role:'CASE_MANAGER',permissions});
   if(p==='/api/auth/csrf')return json({requestToken:'isolated-final-csrf'});
   if(p===`/api/cases/${record.caseId}`)return json(record);
   if(p.endsWith('/parent-binding-status'))return json({caseId:record.caseId,primaryGuardianId:record.primaryContact.guardianId,bindingStatus:'BOUND'});
   if(p.endsWith('/tasks/completion'))return json(completion());
   if(p.endsWith('/questionnaire-versions'))return json([{questionnaireId:'30000000-0000-4000-8000-000000000099',title:'正式新問卷',versions:[{questionnaireVersionId:'60000000-0000-4000-8000-000000000001',respondentRole:'PARENT',versionNumber:'1',versionStatus:'PUBLISHED'}]}]);
   if(p.endsWith('/status-history'))return json({caseId:record.caseId,page:1,pageSize:10,totalCount:caseHistory.length,items:caseHistory});
   if(p.endsWith('/tasks')){
    if(method==='GET')return json(tasks);
    if(!permissions.includes('form.assign'))return json({},403);
    const task={...baseTasks[0],...body,taskId:guid(),caseId:record.caseId,questionnaireTitle:'正式新問卷'};tasks.push(task);return json({...task,taskStatus:'PENDING'},201,{Location:`/api/cases/${record.caseId}/tasks`});
   }
   if(p.includes('/assessment-round/')||p.endsWith('/cancel')){
    if(!permissions.includes('form.assign')||req.headers()['x-earlycare-csrf']!=='isolated-final-csrf')return json({},403);
    if(roundFailure){record.revision++;return json({code:'REVISION_CONFLICT'},roundFailure);}
    if(p.endsWith('/cancel')){
     const task=tasks.find(t=>p.includes(t.taskId));if(!task||!['PENDING','IN_PROGRESS'].includes(task.taskStatus))return json({},409);
     Object.assign(task,{taskStatus:'CANCELLED',cancellationReason:body.reason,cancelledByUserId:actor,cancelledAtUtc:utc});evaluate();return json({caseId:record.caseId,taskId:task.taskId,taskStatus:'CANCELLED',cancellationReason:body.reason,cancelledByUserId:actor,cancelledAtUtc:utc,currentRound:current()});
    }
    if(body.expectedRevision!==record.revision)return json({code:'REVISION_CONFLICT'},409);
    if(['FORM_COMPLETED','COMPLETED'].includes(record.caseStatus))return json({code:'ROUND_STATUS_LOCKED'},409);
    const action=p.split('/').at(-1);record.revision++;if(action==='next')round++,confirmed=null;if(action==='confirm')confirmed=utc;if(action==='reopen')confirmed=null;evaluate();return json(current());
   }
   if(p.includes('/assessment-assignments')){
    if(status)return json({code:'ISOLATED_ERROR'},status);
    if(!permissions.includes(method==='GET'?'case.assignment.read':'case.assignment.manage'))return json({code:'FORBIDDEN'},403);
    if(method==='GET'){
     if(p.endsWith('/candidates')){const term=u.searchParams.get('search')||'',num=+u.searchParams.get('page');return json(people.filter(x=>[x.displayName,x.specialty,x.professionalType].some(v=>v.includes(term))).slice((num-1)*20,num*20));}
     return json(p.endsWith('/history')?{caseId:record.caseId,revision,history}:data());
    }
    if(req.headers()['x-earlycare-csrf']!=='isolated-final-csrf')return json({},403);
    if(body.expectedRevision!==revision)return json({code:'REVISION_CONFLICT'},409);
    const current=data().current;
    const desired=p.endsWith('/revoke')?current.filter(x=>!p.includes(x.assignmentId)).map(x=>x.evaluatorUserId):method==='POST'?[...current.map(x=>x.evaluatorUserId),body.evaluatorUserId]:body.evaluatorUserIds;
    if(JSON.stringify([...desired].sort())!==JSON.stringify(current.map(x=>x.evaluatorUserId).sort())){
     revision++;history=history.map(h=>!h.revokedAtUtc&&!desired.includes(h.evaluatorUserId)?{...h,revokedByUserId:actor,revokedAtUtc:utc,revokedRevision:revision}:h);
     for(const id of desired.filter(id=>!current.some(x=>x.evaluatorUserId===id)))history.push({assignmentId:guid(),evaluatorUserId:id,assignedByUserId:actor,assignedAtUtc:utc,assignedRevision:revision,revokedByUserId:null,revokedAtUtc:null,revokedRevision:null});
    }return json(data());
   }
   return json({},404);
  }
  try{const file=path.resolve(root,'.'+p);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}
 });
 return {context,page,calls,errors,people,id:record.caseId,permissions,seedAssignments:ids=>{revision=1;history=ids.map(id=>({assignmentId:guid(),evaluatorUserId:id,assignedByUserId:actor,assignedAtUtc:utc,assignedRevision:1,revokedByUserId:null,revokedAtUtc:null,revokedRevision:null}));},setStatus:s=>status=s,setCaseStatus:s=>record.caseStatus=s,setRoundFailure:s=>roundFailure=s,tasks,current,completion,data,conflict:()=>{revision++;},go:async(name)=>{await page.goto(origin+'/'+name);await page.waitForFunction(()=>window.StaffAuth?.getCurrentUser());}};
}
module.exports={setup,origin,all};
