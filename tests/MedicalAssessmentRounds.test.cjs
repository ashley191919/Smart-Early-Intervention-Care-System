'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js'),rounds=require('../EarlyInterventionCare.Api/wwwroot/js/medical-assessment-rounds.js');
const {records}=require('./MedicalCaseFixtures.cjs'),base=require('./MedicalTaskFixtures.cjs').tasks;
const caseId=records[0].caseId,actor='30000000-0000-4000-8000-000000000001',utc='2026-12-08T00:00:00Z';
function state(){const s={revision:7,round:2,confirmed:null,status:'WAITING_FORM',calls:[],failure:0,tasks:[{...base[0],assignmentRound:2},{...base[2],assignmentRound:2},{...base[2],taskId:base[3].taskId,assignmentRound:1}]};
 s.current=()=>{const t=s.tasks.filter(t=>t.assignmentRound===s.round&&t.isRequired&&t.taskStatus!=='CANCELLED'),submitted=t.filter(t=>t.taskStatus==='SUBMITTED').length;return {assignmentRound:s.round,assignmentsConfirmedAtUtc:s.confirmed,revision:s.revision,caseStatus:s.status,requiredTaskCount:t.length,requiredSubmittedCount:submitted,allRequiredSubmitted:!!s.confirmed&&t.length>0&&submitted===t.length};};
 s.completion=()=>({caseId,totalTaskCount:s.tasks.length,requiredTaskCount:s.tasks.length,requiredSubmittedCount:2,requiredPendingCount:1,requiredInProgressCount:0,allRequiredSubmitted:false,currentRound:s.current()});
 return s;
}
async function fixture(run){const s=state(),server=http.createServer(async(req,res)=>{let raw='';for await(const c of req)raw+=c;const body=raw?JSON.parse(raw):null,url=new URL(req.url,'http://isolated');s.calls.push({path:url.pathname,method:req.method,body});const json=(v,status=200,headers={})=>{res.writeHead(status,{'Content-Type':'application/json',...headers});res.end(JSON.stringify(v));};
 if(req.method!=='GET'&&s.failure){s.revision++;return json({code:'REVISION_CONFLICT'},s.failure);}
 if(req.method==='GET')return json(url.pathname.endsWith('/completion')?s.completion():url.pathname.endsWith('/tasks')?s.tasks:url.pathname.endsWith('/questionnaire-versions')?[]:{...records[0],revision:s.revision,caseStatus:s.status});
 if(url.pathname.includes('/assessment-round/')){assert.equal(body.expectedRevision,s.revision);const action=url.pathname.split('/').at(-1);s.revision++;if(action==='next')s.round++,s.confirmed=null;if(action==='confirm')s.confirmed=utc;if(action==='reopen')s.confirmed=null;return json(s.current());}
 if(url.pathname.endsWith('/cancel')){const task=s.tasks.find(t=>url.pathname.includes(t.taskId));Object.assign(task,{taskStatus:'CANCELLED',cancellationReason:body.reason,cancelledByUserId:actor,cancelledAtUtc:utc});return json({caseId,taskId:task.taskId,taskStatus:'CANCELLED',cancellationReason:body.reason,cancelledByUserId:actor,cancelledAtUtc:utc,currentRound:s.current()});}
 return json({...body,caseId,taskId:base[1].taskId,taskStatus:'PENDING'},201,{Location:`/api/cases/${caseId}/tasks`});
 });await new Promise(r=>server.listen(0,'127.0.0.1',r));const cookieFetch=(p,o)=>fetch('http://127.0.0.1:'+server.address().port+p,o),apiClient=api.createClient({cookieFetch}),client=rounds.createClient({cookieFetch,apiClient});
 try{await run({s,client,apiClient});}finally{server.closeAllConnections();await new Promise(r=>server.close(r));}}
const context=()=>({caseId,role:'CASE_MANAGER',sessionKey:'synthetic',permissions:['questionnaire.task.read','form.assign']});
test('next confirm reopen use POST and current Case revision only',()=>fixture(async({s,client})=>{
 let r=s.current();for(const action of ['next','confirm','reopen']){const rev=r.revision;r=await client.change(caseId,action,r);const c=s.calls.at(-1);assert.equal(c.path,`/api/cases/${caseId}/assessment-round/${action}`);assert.equal(c.method,'POST');assert.deepEqual(c.body,{expectedRevision:rev});}
 assert.equal(r.assignmentRound,3);assert.equal(r.assignmentsConfirmedAtUtc,null);
}));
test('cancel requires reason, preserves Task and exposes official cancellation audit; current counts exclude it',()=>fixture(async({s,client,apiClient})=>{
 const task=s.tasks[0],r=await client.cancel(caseId,task,s.current(),'  已與家長確認  ');assert.deepEqual(s.calls.at(-1).body,{reason:'已與家長確認'});assert.equal(r.cancelledByUserId,actor);assert.equal(r.cancelledAtUtc,utc);
 const completion=await apiClient.taskCompletion(caseId);assert.equal(completion.currentRound.requiredTaskCount,1);assert.equal(completion.currentRound.allRequiredSubmitted,false);assert.equal(completion.requiredTaskCount,3);assert.equal(s.tasks.length,3);
 assert.equal((await apiClient.tasks(caseId))[0].cancellationReason,'已與家長確認');
}));
test('assignment always transmits the server current round',()=>fixture(async({s,client})=>{await client.assign(caseId,{questionnaireVersionId:base[0].questionnaireVersionId,respondentRole:'PARENT'},s.current(),true);assert.equal(s.calls.at(-1).body.assignmentRound,2);}));
test('submitted, historical, confirmed and terminal rounds never send cancellation or unsafe round changes',()=>fixture(async({s,client})=>{
 for(const task of [s.tasks[1],{...s.tasks[0],assignmentRound:1}])await assert.rejects(client.cancel(caseId,task,s.current(),'理由'));
 for(const patch of [{assignmentsConfirmedAtUtc:utc},{caseStatus:'FORM_COMPLETED'},{caseStatus:'COMPLETED'}])await assert.rejects(client.cancel(caseId,s.tasks[0],{...s.current(),...patch},'理由'));
 for(const caseStatus of ['FORM_COMPLETED','COMPLETED'])for(const action of ['next','confirm','reopen'])await assert.rejects(client.change(caseId,action,{...s.current(),caseStatus}));
 assert.equal(s.calls.length,0);
}));
test('blank reason and malformed current DTO fail before use',()=>fixture(async({s,client})=>{for(const reason of ['','  ','字'.repeat(501)])await assert.rejects(client.cancel(caseId,s.tasks[0],s.current(),reason));for(const patch of [{revision:-1},{assignmentRound:0},{requiredSubmittedCount:9},{allRequiredSubmitted:true}])assert.throws(()=>api.currentRoundDto({...s.current(),...patch}));assert.equal(s.calls.length,0);}));
test('read vs form.assign and double-click protection; successful action reloads status tasks and completion',()=>fixture(async({s,client})=>{
 let c=context();const flow=rounds.createFlow({client,getContext:()=>c});await flow.load();await Promise.all([flow.mutate('confirm'),flow.mutate('confirm')]);assert.equal(s.calls.filter(c=>c.method==='POST').length,1);assert.equal(flow.snapshot().data.completion.currentRound.revision,8);assert.equal(flow.snapshot().phase,'ready');
 c={...c,permissions:['questionnaire.task.read']};await flow.load();await flow.mutate('reopen');assert.equal(s.calls.filter(c=>c.method==='POST').length,1);
}));
test('409 reloads once and does not replay POST',()=>fixture(async({s,client})=>{const flow=rounds.createFlow({client,getContext:context});await flow.load();s.failure=409;const result=await flow.mutate('confirm');assert.equal(s.calls.filter(c=>c.method==='POST').length,1);assert.equal(result.data.completion.currentRound.revision,8);assert.match(result.message,/重新查詢/);}));
for(const status of [403,404,503])test('write '+status+' stays failed without retries',()=>fixture(async({s,client})=>{const flow=rounds.createFlow({client,getContext:context});await flow.load();s.failure=status;const result=await flow.mutate('confirm');assert.equal(result.phase,'error');assert.equal(s.calls.filter(c=>c.method==='POST').length,1);}));
test('late reads cannot restore data after scope reset',async()=>{let finish;const flow=rounds.createFlow({client:{read:()=>new Promise(r=>finish=r)},getContext:context});const pending=flow.load();flow.clear();finish({detail:{},tasks:[],completion:{currentRound:null},versions:[]});await pending;assert.equal(flow.snapshot().data,null);});
test('all necessary tasks cancelled and history submissions never imply current completion',()=>{const s=state();s.tasks[0].taskStatus='CANCELLED';s.tasks[1].taskStatus='CANCELLED';s.confirmed=utc;const result=api.completionDto(s.completion(),caseId);assert.equal(result.currentRound.requiredTaskCount,0);assert.equal(result.currentRound.allRequiredSubmitted,false);assert.equal(result.requiredTaskCount,3);assert.equal(s.tasks[2].taskStatus,'SUBMITTED');});

test('a failed action after an earlier success cannot retain a success receipt',()=>fixture(async({s,client})=>{
 const flow=rounds.createFlow({client,getContext:context});await flow.load();assert.equal((await flow.mutate('confirm')).lastConfirmed,true);
 s.failure=400;const failed=await flow.mutate('reopen');assert.equal(failed.phase,'error');assert.equal(failed.lastConfirmed,false);
}));

const candidate=(id,number='1')=>({questionnaireId:'30000000-0000-4000-8000-000000000001',questionnaireVersionId:'60000000-0000-4000-8000-'+String(id).padStart(12,'0'),respondentRole:'PARENT',versionStatus:'PUBLISHED',versionNumber:number,recommendedQuestionnaireVersionId:'60000000-0000-4000-8000-'+String(id).padStart(12,'0')});
test('automatic assignment uses the sole valid published candidate',()=>{const v=candidate(1);assert.equal(rounds.selectAssignableVersion([v]),v);assert.equal(rounds.selectAssignableVersion([]),null);assert.equal(rounds.selectAssignableVersion([{...v,versionStatus:'DRAFT'}]),null);assert.equal(rounds.selectAssignableVersion([{...v,questionnaireVersionId:'invalid'}]),null);});
test('multiple published versions never imply latest from order or version strings',()=>{for(const pair of [['2','10'],['1.0','2.0'],['synth-a','synth-b']]){const items=pair.map((n,i)=>candidate(i+1,n));assert.equal(rounds.selectAssignableVersion(items),null);assert.equal(rounds.selectAssignableVersion([...items].reverse()),null);}});
test('retired history is not mutated or selected for new assignment',()=>{const old={...candidate(1),versionStatus:'RETIRED'},current=candidate(2),before=JSON.stringify([old,current]);assert.equal(rounds.selectAssignableVersion([old,current]),current);assert.equal(JSON.stringify([old,current]),before);});

test('backend recommendation chooses an explicit member independent of order',()=>{const a=candidate(1),b=candidate(2);a.recommendedQuestionnaireVersionId=b.questionnaireVersionId;for(const rows of [[a,b],[b,a]])assert.equal(rounds.selectAssignableVersion(rows),b);});
test('missing, foreign, conflicting and wrong-role recommendations are rejected',()=>{const a=candidate(1);assert.equal(rounds.selectAssignableVersion([{...a,recommendedQuestionnaireVersionId:null}]),null);assert.equal(rounds.selectAssignableVersion([{...a,recommendedQuestionnaireVersionId:candidate(2).questionnaireVersionId}]),null);const b={...candidate(2),respondentRole:'TEACHER',recommendedQuestionnaireVersionId:a.questionnaireVersionId};assert.equal(rounds.selectAssignableVersion([a,b]),null);assert.equal(rounds.selectAssignableVersion([a,{...candidate(2),questionnaireId:'30000000-0000-4000-8000-000000000002',recommendedQuestionnaireVersionId:a.questionnaireVersionId}]),null);});
