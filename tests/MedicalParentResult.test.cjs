"use strict";
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const result=require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-result.js');
const {records}=require('./MedicalCaseFixtures.cjs'),caseId=records[0].caseId,taskId='40000000-0000-4000-8000-000000000001',versionId='50000000-0000-4000-8000-000000000001',questionnaireId='60000000-0000-4000-8000-000000000001';
const wire=()=>({responseId:questionnaireId,caseId,taskId,questionnaireVersionId:versionId,submittedAtUtc:'2026-12-06T00:00:00Z',answers:[{questionId:'Q1',optionValue:'<img onerror=alert(1)>'}]});
async function fixture(run){let status=200,body=wire(),calls=[];const server=http.createServer(async(req,res)=>{let raw='';for await(const c of req)raw+=c;calls.push({path:req.url,method:req.method,body:raw?JSON.parse(raw):null});res.writeHead(status,{'Content-Type':'application/json'});res.end(JSON.stringify(body));});await new Promise(r=>server.listen(0,'127.0.0.1',r));try{await run({fetch:(p,o)=>fetch('http://127.0.0.1:'+server.address().port+p,o),set:(s,b)=>{status=s;body=b;},calls});}finally{server.closeAllConnections();await new Promise(r=>server.close(r));}}
test('A parent-result uses case/task GUIDs and keeps original answers, strips undeclared fields',()=>fixture(async({fetch,calls})=>{const value=await result.createClient({cookieFetch:fetch}).read(caseId,taskId);assert.equal(value.answers[0].optionValue,wire().answers[0].optionValue);assert.equal(value.taskId,taskId);assert.equal(calls[0].path,`/api/cases/${caseId}/tasks/${taskId}/parent-result`);assert.equal(value.scores,undefined);}));
for(const status of [401,403,404,503])test('A result '+status+' is a typed safe error',()=>fixture(async({fetch,set})=>{set(status,{message:'SECRET'});await assert.rejects(result.createClient({cookieFetch:fetch}).read(caseId,taskId),e=>e.status===status&&!e.message.includes('SECRET'));}));
test('A result rejects wrong IDs, duplicated questions and malformed submitted result',()=>{for(const patch of [{caseId:taskId},{taskId:caseId},{responseId:'bad'},{questionnaireVersionId:'bad'},{submittedAtUtc:'bad'},{answers:[{questionId:'Q',optionValue:'a'},{questionId:'Q',optionValue:'b'}]}])assert.throws(()=>result.adapt({...wire(),...patch},caseId,taskId));});

for(const file of ['snap_iv','clancy','fjuh_intake','fjuh_school','fjuh_satisfaction'])test('historical definition maps all questions and sections: '+file,()=>{
 const snapshot=require('../EarlyInterventionCare.Api/wwwroot/forms/'+file+'.json');
 const answers=snapshot.questions.filter(q=>!q.enableWhen).map(q=>({questionId:q.questionId,optionValue:q.type==='singleChoice'?q.options[0].value:q.type==='multiChoice'?JSON.stringify(q.options.slice(0,2).map(o=>o.value)):q.type==='number'?String(q.min):q.type==='date'?'2026-12-01':'文字答案'}));
 const r=result.adapt({...wire(),answers},caseId,taskId);
 const value=result.definition({...r,definitionSnapshot:snapshot},r);
 assert.equal(value.title,snapshot.title);assert.equal(value.questions.length,snapshot.questions.length);
 assert.ok(value.questions.every(q=>q.text&&q.answer));
 for(const q of snapshot.questions.filter(q=>q.type==='singleChoice'&&!q.enableWhen))assert.equal(value.questions.find(x=>x.questionId===q.questionId).answer,q.options[0].label);
});
test('historical response/version/task mismatches and unmapped answers fail closed',()=>{
 const r=result.adapt(wire(),caseId,taskId),d={...r,definitionSnapshot:{title:'歷史版',questions:[{questionId:'Q1',text:'歷史題目',type:'text'}]}};
 for(const k of ['responseId','questionnaireVersionId','caseId','taskId'])assert.throws(()=>result.definition({...d,[k]:'wrong'},r));
 assert.throws(()=>result.definition({...d,definitionSnapshot:{...d.definitionSnapshot,questions:[]}},r));
 assert.throws(()=>result.definition(d,{...r,answers:[{questionId:'UNKNOWN',optionValue:'a'}]}));
});
for(const role of ['PARENT','TEACHER'])test('role-specific result and definition routes: '+role,async()=>{
 const calls=[];const snapshot={title:'歷史表單',versionNumber:'old',questions:[{questionId:'Q1',text:'原題目',type:'text'}]};
 const client=result.createClient({cookieFetch:async(p,o)=>{calls.push(p);assert.equal(o.cache,'no-store');return Response.json(p.endsWith('/definition')?{...wire(),definitionSnapshot:snapshot}:wire());}});
 const value=await client.readWithDefinition(caseId,taskId,role,versionId);assert.equal(value.definition.questions[0].text,'原題目');
 assert.ok(calls.every(p=>p.includes('/'+role.toLowerCase()+'-result')));assert.equal(calls.length,2);
});
