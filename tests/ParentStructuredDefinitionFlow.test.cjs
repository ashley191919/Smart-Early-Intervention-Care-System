'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot');
const account=require(path.join(root,'parent-mvp/js/parent-account-client.js'));
const fields=require(path.join(root,'parent-mvp/js/form-fields.js'));
const id=n=>'10000000-0000-4000-8000-'+String(n).padStart(12,'0');
const taskId=id(1),caseId=id(2),versionId=id(3),questionnaireId=id(4);
const files=['snap_iv','clancy','fjuh_intake','fjuh_satisfaction','fjuh_school','snap_iv_teacher_technical','clancy_teacher_technical','fjuh_intake_teacher_technical','fjuh_satisfaction_teacher_technical','fjuh_school_parent_technical'];
function definition(file){const d=JSON.parse(fs.readFileSync(path.join(root,'forms',file+'.json'),'utf8'));return {...d,taskId,questionnaireId,questionnaireVersionId:versionId,questions:d.questions.map(q=>({...q,requiredOnSubmit:q.required}))};}
for(const file of files)test(file+' passes both definition-loading gates without adding options',async()=>{
 const d=definition(file);assert.equal(await account.loadDefinition(async()=>d,taskId),d);
 assert(d.questions.every(fields.valid));assert.doesNotThrow(()=>fields.render(d.questions));
});
test('parent school list → definition → partial draft → new client restores → submit → receipt (isolated transport)',async()=>{
 const d=definition('fjuh_school_parent_technical'),window={};
 const comment=d.questions.find(q=>q.type==='textarea');
 vm.runInNewContext(fs.readFileSync(path.join(root,'parent-mvp/js/parent-questionnaire-client.js'),'utf8'),{window});
 let draft={taskId,questionnaireVersionId:versionId,revision:'0',answers:[],respondentName:null,filledOn:null,observation:null,respondentRelationship:null,updatedAtUtc:null,taskStatus:'PENDING'},receipt=null;
 const calls=[];
 const api=async(url,options={})=>{calls.push([url,options.method||'GET']);
  if(url.endsWith('/tasks'))return [{taskId,caseId,questionnaireId,questionnaireVersionId:versionId,questionnaireTitle:d.title,versionNumber:d.versionNumber,respondentRole:'PARENT',taskStatus:receipt?'SUBMITTED':draft.taskStatus,isRequired:true,assignmentRound:2}];
  if(url.endsWith('/questionnaire'))return d;
  if(url.endsWith('/receipt'))return receipt;
  if(url.endsWith('/draft')&&!options.method)return structuredClone(draft);
  const body=JSON.parse(options.body);assert.equal(body.questionnaireVersionId,versionId);assert.equal(String(body.expectedRevision),draft.revision);
  if(url.endsWith('/draft')){draft={...draft,...body,revision:String(Number(draft.revision)+1),updatedAtUtc:'2026-12-17T01:00:00Z',taskStatus:'IN_PROGRESS'};return structuredClone(draft);}
  if(url.endsWith('/submit')){assert.equal(body.answers.length,d.questions.length);receipt={taskId,questionnaireVersionId:versionId,responseId:id(5),taskStatus:'SUBMITTED',submittedAtUtc:'2026-12-17T01:01:00Z',replayed:false};return receipt;}
  throw new Error('Unexpected route '+url);
 };
 const tasks=await account.loadTasks(api,caseId);await account.loadDefinition(api,tasks[0].taskId);
 let client=window.EarlyCareParentQuestionnaireClient.create(api,()=>id(6));await client.draft(taskId);
 const input={questionnaireVersionId:versionId,respondentName:'合成家長',filledOn:'2026-12-17',respondentRelationship:'MOTHER',observation:null,answers:[{questionId:comment.questionId,optionValue:'草稿觀察'}]};
 await client.save(taskId,input);
 client=window.EarlyCareParentQuestionnaireClient.create(api,()=>id(7));const restored=await client.draft(taskId);
 assert.equal(restored.answers[0].optionValue,'草稿觀察');assert.doesNotThrow(()=>fields.render(d.questions,restored.answers));
 const complete={...input,answers:d.questions.map(q=>({questionId:q.questionId,optionValue:q.type==='textarea'?'草稿觀察':q.options[0].value}))};
 assert.equal((await client.submit(taskId,complete)).responseId,id(5));assert.equal((await client.receipt(taskId,versionId)).taskStatus,'SUBMITTED');
 assert.equal((await account.loadTasks(api,caseId))[0].taskStatus,'SUBMITTED');assert.equal(calls.filter(([url,method])=>url.endsWith('/submit')&&method==='POST').length,1);
});
test('parent loader still rejects broken choices, duplicate IDs, malformed options and legacy missing options',async()=>{
 const base=definition('fjuh_school_parent_technical');
 for(const change of [d=>delete d.questions[0].options,d=>d.questions[0].options=[],d=>d.questions[1].options=null,d=>d.questions[1].questionId=d.questions[0].questionId,d=>{delete d.schemaVersion;delete d.questions.find(q=>q.type==='textarea').options;}]){
  const d=structuredClone(base);change(d);await assert.rejects(account.loadDefinition(async()=>d,taskId),/問卷內容格式有誤/);
 }
});

test('actual parent list-opening handler navigates the school task to the structured page',async()=>{
 const window={EarlyCareParentClient:account},destinations=[],nodes=new Map();
 vm.runInNewContext(fs.readFileSync(path.join(root,'parent-mvp/js/parent-questionnaire-client.js'),'utf8'),{window});
 vm.runInNewContext(fs.readFileSync(path.join(root,'parent-mvp/js/parent-questionnaire-ui.js'),'utf8'),{window,location:{assign:url=>destinations.push(url)},crypto:{randomUUID:()=>id(6)}});
 const modal={open:false,classList:{add(){}},addEventListener(){},querySelector(selector){if(!nodes.has(selector))nodes.set(selector,{});return nodes.get(selector);},showModal(){this.open=true;}};
 const ui=window.EarlyCareParentFormUI.create({api:async()=>definition('fjuh_school_parent_technical'),modal,closeDialog:async()=>true,reload:async()=>true,onAccessError:e=>{throw e;}});
 await ui.open(taskId);assert.deepEqual(destinations,['/structured-questionnaire.html?role=parent&taskId='+taskId]);
});
