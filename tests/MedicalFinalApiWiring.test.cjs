'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict');
const root='../EarlyInterventionCare.Api/wwwroot/js/',api=require(root+'medical-api.js'),edit=require(root+'medical-case-edit-api.js'),dashboard=require(root+'medical-dashboard-data.js'),binding=require(root+'medical-parent-binding-api.js'),rounds=require(root+'medical-assessment-rounds.js');
const original=()=>structuredClone(require('./MedicalPrimaryContactFixtures.cjs').contactRecord('contact'));
const record=original(),id=record.caseId,guardian=record.primaryContact.guardianId;
const mask=r=>({...r,childName:'合○兒',nationalId:undefined,address:undefined,primaryContact:{...r.primaryContact,displayName:'合○人',phone:'0912***678',email:undefined}});
const eligible={canIssue:true,reason:null,activeInvitationExpiresAtUtc:null};
for(const failure of [400,403,404,409,503])test('sensitive '+failure+' keeps ordinary case and disables raw editing',async()=>{
 const calls=[],client=edit.createClient({allowCandidateRequests:true,cookieFetch:async(p,o)=>{calls.push([p,o]);return p.endsWith('/sensitive')?Response.json({}, {status:failure}):p.endsWith('/parent-binding-status')?Response.json({caseId:id,bindingStatus:'UNBOUND'}):Response.json(mask(record));}});
 {const dto=await client.load(id);assert.equal(dto.sensitiveAvailable,false);assert.equal(dto.primaryContact.phone,'0912***678');await assert.rejects(client.save(id,{childName:dto.childName,revision:dto.revision}),{status:400});assert.equal(calls.filter(x=>x[1].method==='PUT').length,0);}
});
test('known permission denial never calls sensitive and relationship may be changed alone',async()=>{
 let r=original(),body;const calls=[];const c=edit.createClient({allowCandidateRequests:true,canReadSensitive:()=>false,cookieFetch:async(p,o)=>{calls.push(p);if(o.method==='PUT'){body=JSON.parse(o.body);r.revision++;r.primaryContact.relationship=body.relationship;}return p.endsWith('/parent-binding-status')?Response.json({caseId:id,bindingStatus:'BOUND'}):Response.json(mask(r));}});
 const dto=await c.load(id);assert.equal(dto.identityEditable,false);await c.savePrimaryContact(id,{caseRevision:dto.revision,guardianRevision:dto.contact.revision,relationship:'FATHER'});assert.deepEqual(Object.keys(body).sort(),['caseRevision','guardianRevision','relationship']);assert.ok(!calls.some(p=>p.endsWith('/sensitive')));
});
test('sensitive disclosure, masked PUT receipt, explicit address clear and fresh revisions',async()=>{
 let r=original(),body;const c=edit.createClient({allowCandidateRequests:true,cookieFetch:async(p,o)=>{if(o.method==='PUT'){body=JSON.parse(o.body);r={...r,...body,revision:r.revision+1};return Response.json(mask(r));}return Response.json(p.endsWith('/sensitive')?r:p.endsWith('/parent-binding-status')?{caseId:id,bindingStatus:'UNBOUND'}:mask(r));}});
 const dto=await c.load(id);assert.equal(dto.sensitiveAvailable,true);const fresh=await c.save(id,{childName:'合成更新',birthDate:r.birthDate,sex:r.sex,revision:r.revision,address:null,clearAddress:true});assert.equal(fresh.revision,dto.revision+1);assert.equal(body.address,null);assert.equal(body.clearAddress,true);assert.equal(Object.hasOwn(body,'nationalId'),false);
});
for(const status of [400,401,403,404,409])test('primary contact '+status+' no retry and no masked submission',async()=>{
 let calls=0;const c=edit.createClient({allowCandidateRequests:true,cookieFetch:async()=>{calls++;return Response.json({message:'SECRET'},{status});}});
 await assert.rejects(c.savePrimaryContact(id,{caseRevision:1,guardianRevision:1,relationship:'MOTHER'}),e=>e.status===status&&!e.message.includes('SECRET'));assert.equal(calls,1);
 for(const key of ['displayName','phone','email'])await assert.rejects(c.savePrimaryContact(id,{caseRevision:1,guardianRevision:1,relationship:'MOTHER',[key]:'合***'}),{status:400});assert.equal(calls,1);
});
test('eligibility prevents issuance and preserves active invite expiry',async()=>{
 const calls=[];const c=binding.createCandidateClient({allowCandidateRequests:true,cookieFetch:async p=>{calls.push(p);return Response.json({canIssue:false,reason:'INVITATION_ALREADY_ACTIVE',activeInvitationExpiresAtUtc:'2026-12-12T00:00:00Z'});}});
 assert.equal((await c.eligibility(id,guardian)).canIssue,false);await assert.rejects(c.issue(id,guardian),{status:409});assert.ok(calls.every(p=>p.endsWith('/invitation-eligibility')));
});
test('dashboard forwards page and opaque snapshot with legacy cursor compatibility',async()=>{
 const calls=[],read=dashboard.createSnapshotReader({cookieFetch:async p=>{calls.push(new URL(p,'https://isolated.invalid'));return Response.json({});}});
 await read({filter:'all',cursor:null,pageSize:20,page:2,snapshotToken:'opaque+/='});assert.equal(calls[0].searchParams.get('snapshot'),'opaque+/=');assert.equal(calls[0].searchParams.get('page'),'2');assert.equal(calls[0].searchParams.has('cursor'),false);
 await read({filter:'completed',cursor:'legacy+/=',pageSize:20});assert.equal(calls[1].searchParams.get('cursor'),'legacy+/=');assert.equal(calls[1].searchParams.has('page'),false);
});
for(const sort of ['default','newest','oldest','code'])test('server sorting '+sort+' retains search filter and page',async()=>{
 let query;const c=api.createClient({cookieFetch:async p=>{query=new URL(p,'https://isolated.invalid').searchParams;return Response.json({items:[],page:3,pageSize:10,totalCount:0});}});await c.searchCases({sort,filter:'in-progress',search:'合○',page:3,pageSize:10});assert.equal(query.get('sort'),sort);assert.equal(query.get('page'),'3');assert.equal(query.get('search'),'合○');assert.equal(query.get('filter'),'in-progress');
});
const items=[{questionnaireVersionId:'60000000-0000-4000-8000-000000000001',respondentRole:'PARENT',assignmentRound:2,isRequired:true},{questionnaireVersionId:'60000000-0000-4000-8000-000000000002',respondentRole:'TEACHER',assignmentRound:2,isRequired:true}];
for(const status of [200,201,409])test('batch '+status+' exact DTO no automatic retry',async()=>{
 let calls=0;const c=api.createClient({cookieFetch:async(p,o)=>{calls++;assert.equal(p,`/api/cases/${id}/tasks/batch`);assert.deepEqual(JSON.parse(o.body),{items});return Response.json(status===409?{code:'ASSIGNMENT_EXISTS'}:{replayed:status===200,items:items.map((x,i)=>({taskId:'80000000-0000-4000-8000-'+String(i+1).padStart(12,'0'),questionnaireVersionId:x.questionnaireVersionId,respondentRole:x.respondentRole,assignmentRound:2,taskStatus:'PENDING'}))},{status});}});
 if(status===409)await assert.rejects(c.assignBatch(id,items),{status:409});else assert.equal((await c.assignBatch(id,items)).replayed,status===200);assert.equal(calls,1);
});
test('batch validates limits and same round before transport',async()=>{let calls=0;const c=api.createClient({cookieFetch:()=>calls++});for(const x of [[],Array(51).fill(items[0]),[items[0],{...items[1],assignmentRound:3}],[{...items[0],isRequired:false}]])await assert.rejects(c.assignBatch(id,x),{status:400});assert.equal(calls,0);});
test('unknown batch outcome cannot be blindly re-posted',async()=>{
 let calls=0;const current={assignmentRound:2,caseStatus:'WAITING_FORM',assignmentsConfirmedAtUtc:null};const c={read:async()=>({completion:{currentRound:current}}),assignBatch:async()=>{calls++;throw Error('unknown');}};
 const flow=rounds.createFlow({client:c,getContext:()=>({caseId:id,sessionKey:'isolated',role:'CASE_MANAGER',permissions:['form.assign','questionnaire.task.read']}),includeHistory:false});await flow.load();await flow.mutate('assign',{versions:[{}]});await flow.mutate('assign',{versions:[{}]});assert.equal(calls,1);assert.equal(flow.snapshot().phase,'error');
});
test('current completion accepts server optional count, excludes cancellation and never derives COMPLETED',()=>{
 const current={assignmentRound:2,assignmentsConfirmedAtUtc:'2026-12-11T00:00:00Z',revision:1,caseStatus:'FORM_COMPLETED',requiredTaskCount:2,requiredSubmittedCount:2,allRequiredSubmitted:true};assert.equal(api.currentRoundDto(current).caseStatus,'FORM_COMPLETED');assert.throws(()=>api.currentRoundDto({...current,requiredTaskCount:0,requiredSubmittedCount:0}));
});
test('current appointment and source task read summaries and empty states',async()=>{
 const appointments=require(root+'medical-appointments.js'),follow=require(root+'medical-follow-up-tasks.js');const source='70000000-0000-4000-8000-000000000001',paths=[];
 const options={enabled:true,cookieFetch:async p=>{paths.push(p);return Response.json(p.endsWith('/current')?{appointment:null}:{followUpTask:{followUpTaskId:source,sourceContactRecordId:source,dueDate:'2026-12-12',status:'PENDING',revision:1}});}};
 assert.equal(await appointments.createClient(options).current(id),null);assert.equal((await follow.createClient(options).bySource(id,source)).sourceContactRecordId,source);assert.deepEqual(paths,[`/api/cases/${id}/appointments/current`,`/api/cases/${id}/follow-up-tasks/by-source/${source}`]);
});
test('masked Guardian directory and masked creation receipt retain usable identifiers only',()=>{
 const adapter=require(root+'medical-case-create-adapter.js');const r=mask(record);const g={...r.primaryContact};assert.equal(adapter.guardianDto(g).guardianId,guardian);
 const contract=adapter.createContractAdapter();assert.equal(contract.created({...r,caseStatus:'NEW',revision:0}).caseId,id);
});
for(const role of ['PARENT','TEACHER'])test(role+' historical result retains actual respondent observation and version',async()=>{
 const result=require(root+'medical-parent-result.js'),taskId='40000000-0000-4000-8000-000000000001',raw={caseId:id,taskId,responseId:'80000000-0000-4000-8000-000000000001',questionnaireVersionId:items[0].questionnaireVersionId,submittedAtUtc:'2026-12-11T00:00:00Z',answers:[],respondentRole:role,respondentName:'合成填答者',observation:'合成補充觀察',versionNumber:'2026.1'};
 const c=result.createClient({cookieFetch:async p=>Response.json(p.endsWith('/definition')?{...raw,definitionSnapshot:{title:'歷史快照',questions:[{questionId:'q',text:'合成題',type:'text'}]}}:raw)});const value=await c.readWithDefinition(id,taskId,role,raw.questionnaireVersionId);assert.equal(value.respondentName,'合成填答者');assert.equal(value.observation,'合成補充觀察');assert.equal(value.versionNumber,'2026.1');assert.equal(value.definition.title,'歷史快照');
});
