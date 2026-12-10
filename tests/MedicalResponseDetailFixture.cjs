'use strict';
const base=require('./MedicalFormRecordsFixture.cjs');
const files=['clancy','fjuh_satisfaction','fjuh_intake','snap_iv','fjuh_school'];
async function setup(browser,viewport,permissions=base.all,options={}){
 const x=await base.setup(browser,viewport,permissions);
 x.tasks.forEach(t=>{t.taskStatus='SUBMITTED';t.submittedAtUtc='2026-12-06T00:00:00Z';});
 await x.page.route(/\/api\/cases\/[^/]+\/tasks\/[^/]+\/(parent|teacher)-result(\/definition)?$/,r=>{
  const u=new URL(r.request().url()),task=x.tasks.find(t=>u.pathname.includes(t.taskId));if(!task)return r.abort();
  x.calls.push({p:u.pathname,method:r.request().method()});
  const snapshot=structuredClone(require('../EarlyInterventionCare.Api/wwwroot/forms/'+files[options.form??0]+'.json'));
  snapshot.versionNumber='historical-synthetic-v1';
  if(options.long){snapshot.title+='長名稱'.repeat(80);snapshot.questions[0].text+='長題目'.repeat(100);}
  const answers=snapshot.questions.filter(q=>!q.enableWhen).map(q=>({questionId:q.questionId,optionValue:q.type==='singleChoice'?q.options[0].value:q.type==='multiChoice'?JSON.stringify(q.options.slice(0,2).map(o=>o.value)):q.type==='number'?'0':q.type==='date'?'2026-12-01':options.long?'完整長文字答案\n'.repeat(100):'隔離合成文字答案'}));
  if(options.missingAnswer)answers.splice(0,1);
  const value={caseId:x.id,taskId:task.taskId,responseId:'80000000-0000-4000-8000-000000000001',questionnaireVersionId:task.questionnaireVersionId,submittedAtUtc:task.submittedAtUtc,answers};
  if(task.respondentRole==='TEACHER')value.observation='團體活動需要口語提示。\n持續觀察語言溝通及同儕互動。';
  if(u.pathname.endsWith('/definition'))value.definitionSnapshot=options.noDefinition?null:snapshot;
  return r.fulfill({status:options.status||200,contentType:'application/json',body:JSON.stringify(value)});
 });
 x.detail=(role='PARENT')=>'response-detail.html?source=api&caseId='+x.id+'&taskId='+x.tasks.find(t=>t.respondentRole===role).taskId;
 return x;
}
module.exports={setup,files,origin:base.origin,all:base.all};
