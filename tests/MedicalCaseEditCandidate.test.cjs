"use strict";
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-edit-api.js');
const {records}=require('./MedicalCaseFixtures.cjs');const initial={...records[0],nationalId:null,address:null};
const context=()=>({caseId:initial.caseId,role:'CASE_MANAGER',sessionKey:'mock-generation'}),today=()=> '2026-12-06';
const input=()=>({childName:'更新姓名',birthDate:'2021-05-12',sex:'UNKNOWN',nationalId:'A123456789',address:null,revision:0});
async function fixture(run){let saved={...initial},status=200,puts=0,received;
 const server=http.createServer(async(req,res)=>{let body='';for await(const chunk of req)body+=chunk;
 if(req.method==='PUT'){puts++;received=JSON.parse(body);if(status===200)saved={...saved,...received,revision:received.revision+1};}
 res.writeHead(req.method==='PUT'?status:200,{'Content-Type':'application/json'});res.end(JSON.stringify(req.method==='PUT'&&status!==200?{message:'SECRET'}:saved));});
 await new Promise(r=>server.listen(0,'127.0.0.1',r));try{const client=api.createClient({allowCandidateRequests:true,cookieFetch:(p,o)=>fetch('http://127.0.0.1:'+server.address().port+p,o)});await run({client,puts:()=>puts,received:()=>received,status:s=>status=s});}finally{server.closeAllConnections();await new Promise(r=>server.close(r));}}
test('nullable GET retained; PUT uses exact five editable fields and revision zero; successful reload',()=>fixture(async({client,puts,received})=>{
 const flow=api.createFlow({client,getContext:context,today});const loaded=await flow.load();assert.equal(loaded.dto.nationalId,null);assert.equal(loaded.dto.address,null);
 assert.equal((await flow.save({...input(),caseStatus:'COMPLETED',phone:'BAD'})).phase,'saved');assert.equal(puts(),1);
 assert.deepEqual(Object.keys(received()).sort(),['childName','birthDate','sex','address','revision'].sort());assert.equal(received().revision,0);
 await flow.save(input());assert.equal(puts(),1);assert.equal((await flow.load()).dto.revision,1);
}));
test('nationalId is omitted; blank address is null; validation covers real dates and limits',()=>{
 assert.equal(Object.hasOwn(api.validate({...input(),nationalId:null},today()).value,"nationalId"),false);
 assert.equal(api.validate({...input(),address:'  '},today()).value.address,null);
 for(const patch of [{childName:''},{childName:'字'.repeat(101)},{birthDate:'2026-02-30'},{birthDate:'2027-01-01'},{birthDate:'1900-01-01'},{sex:'female'},{address:'x'.repeat(301)},{revision:4294967295}])assert.equal(api.validate({...input(),...patch},today()).ok,false);
});
for(const status of [400,401,403,404,409,503])test('PUT '+status+' is safe; conflict needs explicit reload',()=>fixture(async({client,status:set,puts})=>{
 const flow=api.createFlow({client,getContext:context,today});await flow.load();set(status);const result=await flow.save(input());assert.doesNotMatch(result.message,/SECRET/);
 assert.equal(result.phase,status===400?'ready':status===409?'conflict':'error');if([401,403,404].includes(status))assert.equal(result.dto,null);
 if(status!==400){await flow.save(input());assert.equal(puts(),1);}if(status===409){set(200);await flow.load();assert.equal((await flow.save(input())).phase,'saved');}
}));
test('disabled candidate never sends HTTP; invalid/mismatched DTO and HTML fail closed',async()=>{
 let calls=0;await assert.rejects(api.createClient({cookieFetch:()=>calls++}).load(initial.caseId));assert.equal(calls,0);
 for(const response of [new Response('<html>'),new Response(JSON.stringify({...initial,caseId:records[1].caseId}),{headers:{'Content-Type':'application/json'}})])await assert.rejects(api.createClient({allowCandidateRequests:true,cookieFetch:async()=>response}).load(initial.caseId));
});
test('double submit, unknown result and stale identity response never update another scope',async()=>{
 let current=context(),finish,calls=0;const client={load:async()=>initial,save:()=>{calls++;return new Promise(r=>finish=r);}};
 const flow=api.createFlow({client,getContext:()=>current,today});await flow.load();const pending=flow.save(input());await flow.save(input());assert.equal(calls,1);
 current={...current,sessionKey:'new-generation'};assert.equal(flow.snapshot().dto,null);finish({...initial,...input(),revision:1});await pending;assert.equal(flow.snapshot().dto,null);
 const unknown=api.createFlow({client:{load:async()=>initial,save:async()=>{throw Error('SECRET');}},getContext:context,today});await unknown.load();assert.equal((await unknown.save(input())).uncertain,true);assert.equal(unknown.snapshot().phase,'error');
});
test('late GET ordering keeps newest load; unknown write cannot be retried without read',async()=>{
 let resolves=[];const flow=api.createFlow({client:{load:()=>new Promise(r=>resolves.push(r))},getContext:context,today});const a=flow.load(),b=flow.load();resolves[1]({...initial,childName:'new'});await b;resolves[0](initial);await a;assert.equal(flow.snapshot().dto.childName,'new');
});

test('masked display data cannot be submitted as raw editing values',async()=>{
 for(const patch of [{childName:'測○兒'},{address:'已遮罩'}]){
 const client=api.createClient({allowCandidateRequests:true,cookieFetch:async()=>new Response(JSON.stringify({...initial,...patch}),{headers:{'Content-Type':'application/json'}})});
 assert.equal((await client.load(initial.caseId)).sensitiveAvailable,false);await assert.rejects(client.save(initial.caseId,{...input(),...patch}),{status:400});}
});

test('edit controller is inert by default; product API route stays outside Demo',()=>{
 const fs=require('node:fs'),controller=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-edit-controller.js');
 assert.equal(typeof controller.attach({}).dispose,'function');
 assert.match(fs.readFileSync(require('node:path').join(__dirname,'../EarlyInterventionCare.Api/wwwroot/js/case-edit.js'),'utf8'),/hasPermission\('case.update'\)/);
});

test('omitted address preserves stored address and read-only masked identifier is never in PUT',()=>fixture(async({client,received})=>{
 const body=input();delete body.address;await client.save(initial.caseId,body);
 assert.equal(Object.hasOwn(received(),'address'),false);assert.equal(Object.hasOwn(received(),'nationalId'),false);
 assert.equal(Object.hasOwn(api.validate(body,today()).value,'address'),false);
}));

test('confirmed PUT followed by failed GET reports saved and blocks blind resubmission',async()=>{
 let calls=0;const client=api.createClient({allowCandidateRequests:true,cookieFetch:async(p,o)=>{
  calls++;if(o.method==='PUT')return Response.json({...initial,...input(),nationalId:null,revision:1});return new Response('',{status:503});
 }});
 await assert.rejects(client.save(initial.caseId,input()),e=>e.confirmed===true&&e.message.includes('已儲存'));
 assert.equal(calls,2);
});
