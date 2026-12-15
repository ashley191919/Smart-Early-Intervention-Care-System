'use strict';
const base=require('./MedicalFinalWiringFixture.cjs');
const qid=n=>'30000000-0000-4000-8000-'+String(n).padStart(12,'0'),vid=n=>'60000000-0000-4000-8000-'+String(n).padStart(12,'0');
const forms=[{questionnaireId:qid(20),title:'SNAP-IV 評量表',versions:[{questionnaireVersionId:vid(20),respondentRole:'PARENT',versionNumber:'1.0',versionStatus:'PUBLISHED'},{questionnaireVersionId:vid(21),respondentRole:'TEACHER',versionNumber:'1.0',versionStatus:'PUBLISHED'}]},
 {questionnaireId:qid(21),title:'克氏行為量表',versions:[{questionnaireVersionId:vid(22),respondentRole:'PARENT',versionNumber:'2.0',versionStatus:'PUBLISHED'},{questionnaireVersionId:vid(23),respondentRole:'TEACHER',versionNumber:'1.1',versionStatus:'PUBLISHED'}]},
 {questionnaireId:qid(22),title:'輔大醫院早期療育兒童家長對早期療育服務滿意度調查表',versions:[{questionnaireVersionId:vid(24),respondentRole:'PARENT',versionNumber:'1',versionStatus:'PUBLISHED'}]},
 {questionnaireId:qid(23),title:'輔仁大學附設醫院 早療評估個案基本資料（家長版）',versions:[{questionnaireVersionId:vid(26),respondentRole:'PARENT',versionNumber:'1',versionStatus:'PUBLISHED'}]},
 {questionnaireId:qid(24),title:'自編學校行為問卷',versions:[{questionnaireVersionId:vid(27),respondentRole:'TEACHER',versionNumber:'1',versionStatus:'PUBLISHED'}]}];
// Display-order and role combinations belong only to this synthetic catalog.
// They do not establish the clinical roles or availability of real questionnaires.
forms.splice(0,forms.length,forms[1],forms[2],forms[3],forms[0],forms[4]);
async function setup(browser,viewport,permissions=base.all,options={}){
 const x=await base.setup(browser,viewport,permissions);x.tasks.splice(0);const catalog=structuredClone(options.catalog||forms);if(options.long)catalog[0].title='兒童發展與日常生活觀察問卷'.repeat(12);
 if(options.allRoles)for(const [i,form]of catalog.entries())for(const role of ['PARENT','TEACHER'])if(!form.versions.some(v=>v.respondentRole===role))form.versions.push({questionnaireVersionId:vid(100+i*2+(role==='TEACHER'?1:0)),respondentRole:role,versionNumber:'fixture-role-1',versionStatus:'PUBLISHED'});
 if(options.multiversion)catalog.find(f=>f.questionnaireId===qid(20)).versions.push({...catalog.find(f=>f.questionnaireId===qid(20)).versions[0],questionnaireVersionId:vid(25),versionNumber:'2.0'});
 if(options.duplicate)x.tasks.push({...require('./MedicalTaskFixtures.cjs').tasks[3],questionnaireId:qid(20),questionnaireVersionId:vid(20),respondentRole:'PARENT',assignmentRound:2});
 if(options.role)await x.page.route('**/api/auth/me',r=>r.fulfill({contentType:'application/json',body:JSON.stringify({userId:qid(99),username:'隔離人員',role:options.role,permissions})}));
 await x.page.route('**/questionnaire-versions',r=>r.fulfill({contentType:'application/json',body:JSON.stringify(catalog.map(form=>({...form,recommendedVersions:form.recommendedVersions??['PARENT','TEACHER'].map(role=>{const candidates=form.versions.filter(v=>v.respondentRole===role&&v.versionStatus==='PUBLISHED');const chosen=options.recommendedLatest&&form.questionnaireId===qid(20)&&role==='PARENT'?candidates.find(v=>v.questionnaireVersionId===vid(25)):candidates.length===1?candidates[0]:null;return {respondentRole:role,questionnaireVersionId:chosen?.questionnaireVersionId??null};})})))}));
 if(options.confirmed)await x.page.route('**/tasks/completion',r=>r.fulfill({contentType:'application/json',body:JSON.stringify({...x.completion(),currentRound:{...x.current(),assignmentsConfirmedAtUtc:'2026-12-08T00:00:00Z'}})}));
 const posts=[];let failure=0,batchSequence=200;
 await x.page.route('**/tasks/batch',async r=>{
  const req=r.request(),items=req.postDataJSON().items;posts.push({items,headers:req.headers()});const json=(body,status)=>r.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
  if(failure)return json({code:'ASSIGNMENT_EXISTS'},failure);
  if(!permissions.includes('form.assign')||options.role&&options.role!=='CASE_MANAGER'||req.headers()['x-earlycare-csrf']!=='isolated-final-csrf')return json({},403);
  if(!Array.isArray(items)||!items.length||items.length>50||x.current().assignmentsConfirmedAtUtc)return json({},409);
  const keys=new Set(),selected=[];for(const item of items){const form=catalog.find(f=>f.versions.some(v=>v.questionnaireVersionId===item.questionnaireVersionId)),v=form?.versions.find(v=>v.questionnaireVersionId===item.questionnaireVersionId),key=form?.questionnaireId+':'+item.respondentRole;if(!v||v.versionStatus!=='PUBLISHED'||v.respondentRole!==item.respondentRole||item.isRequired!==true||item.assignmentRound!==x.current().assignmentRound||keys.has(key)||x.tasks.some(t=>t.questionnaireId===form.questionnaireId&&t.respondentRole===item.respondentRole&&t.assignmentRound===item.assignmentRound))return json({},409);keys.add(key);selected.push({form,v,item});}
  const result=selected.map(({form,v,item})=>{const task={...require('./MedicalTaskFixtures.cjs').tasks[0],...item,caseId:x.id,taskId:'80000000-0000-4000-8000-'+String(++batchSequence).padStart(12,'0'),questionnaireId:form.questionnaireId,questionnaireTitle:form.title,versionNumber:v.versionNumber,taskStatus:'PENDING',submittedAtUtc:null};x.tasks.push(task);return {taskId:task.taskId,questionnaireVersionId:task.questionnaireVersionId,respondentRole:task.respondentRole,assignmentRound:task.assignmentRound,taskStatus:task.taskStatus};});return json({replayed:false,items:result},201);
 });
 await x.page.route('**/tasks',async r=>{
  const req=r.request();if(req.method()==='GET')return r.fallback();const body=req.postDataJSON();posts.push({body,headers:req.headers()});
  if(failure)return r.fulfill({status:failure,contentType:'application/json',body:JSON.stringify({code:'ASSIGNMENT_EXISTS'})});
  const form=catalog.find(f=>f.versions.some(v=>v.questionnaireVersionId===body.questionnaireVersionId)),v=form?.versions.find(v=>v.questionnaireVersionId===body.questionnaireVersionId);
  if(!v||req.headers()['x-earlycare-csrf']!=='isolated-final-csrf'||body.respondentRole!==v.respondentRole||body.assignmentRound!==x.current().assignmentRound||x.current().assignmentsConfirmedAtUtc||x.tasks.some(t=>t.questionnaireId===form.questionnaireId&&t.respondentRole===body.respondentRole&&t.assignmentRound===body.assignmentRound))return r.fulfill({status:409,contentType:'application/json',body:'{}'});
  const task={...require('./MedicalTaskFixtures.cjs').tasks[0],...body,taskId:'80000000-0000-4000-8000-000000000099',questionnaireId:form.questionnaireId,questionnaireTitle:form.title,versionNumber:v.versionNumber};x.tasks.push(task);return r.fulfill({status:201,headers:{'Content-Type':'application/json',Location:'/api/cases/'+x.id+'/tasks'},body:JSON.stringify(task)});
 });
 return {...x,posts,catalog,setFailure:n=>failure=n,goAssign:()=>x.go('form-assign.html?source=api&caseId='+x.id)};
}
module.exports={setup,origin:base.origin,all:base.all};
