"use strict";
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-contact-records-api.js');
const id='20000000-0000-4000-8000-000000000001',actor='30000000-0000-4000-8000-000000000001';
const context=()=>({caseId:id,role:'CASE_MANAGER',sessionKey:'mock-generation'});
const input=()=>({contactDate:'2026-12-06',contactTime:'00:00',contactMethod:'phone',contactTarget:'primary-contact',contactResult:'contacted',note:'  合成聯絡\n保留換行  '});
const record=(n=1)=>({contactRecordId:'40000000-0000-4000-8000-'+String(n).padStart(12,'0'),caseId:id,...api.validate(input()).value,createdByUserId:actor,updatedByUserId:actor,createdAtUtc:'2026-12-06T00:00:00Z',updatedAtUtc:'2026-12-06T00:00:00Z'});
async function fixture(run){let rows=[],posts=0,gets=0,status=201,getStatus=200,received;
 const server=http.createServer(async(req,res)=>{let body='';for await(const c of req)body+=c;
 if(req.method==='POST'){posts++;received=JSON.parse(body);if(status===201)rows.unshift({...record(posts),...received});res.writeHead(status,{'Content-Type':'application/json'});res.end(JSON.stringify(status===201?rows[0]:{message:'SECRET'}));}
 else{gets++;const url=new URL(req.url,'http://test');const page=+url.searchParams.get('page'),size=+url.searchParams.get('pageSize');res.writeHead(getStatus,{'Content-Type':'application/json'});res.end(JSON.stringify(getStatus===200?rows.slice((page-1)*size,page*size):{message:'SECRET'}));}});
 await new Promise(r=>server.listen(0,'127.0.0.1',r));try{await run({client:api.createClient({allowCandidateRequests:true,cookieFetch:(p,o)=>fetch('http://127.0.0.1:'+server.address().port+p,o)}),posts:()=>posts,gets:()=>gets,status:s=>status=s,getStatus:s=>getStatus=s,received:()=>received,setRows:r=>rows=r});}finally{server.closeAllConnections();await new Promise(r=>server.close(r));}}
test('empty GET; POST maps exact enums/fields, midnight, trims outside only, then refreshes first page',()=>fixture(async({client,posts,gets,received})=>{
 const flow=api.createFlow({client,getContext:context});assert.equal((await flow.load()).phase,'empty');
 const saved=await flow.create({...input(),createdByUserId:'forged'});assert.equal(saved.writePhase,'saved');assert.equal(saved.rows.length,1);assert.equal(gets(),2);
 assert.deepEqual(Object.keys(received()).sort(),['contactDate','contactTime','contactMethod','contactTarget','contactResult','note'].sort());assert.equal(received().note,'合成聯絡\n保留換行');
 await flow.create(input());assert.equal(posts(),1);assert(flow.newRecord());await flow.create(input());assert.equal(posts(),2);
}));
test('page bounds, empty later page and no duplicate record IDs',()=>fixture(async({client,setRows})=>{setRows([record(1),record(2),record(3)]);const flow=api.createFlow({client,getContext:context,pageSize:2});assert.equal((await flow.load(1)).rows.length,2);assert.equal((await flow.load(2)).rows.length,1);assert.equal((await flow.load(3)).phase,'empty');await assert.rejects(client.list(id,0));setRows([record(1),record(1)]);await assert.rejects(client.list(id));}));
for(const status of [400,401,403,404,409,503])test('POST '+status+' no false success or unsafe resend',()=>fixture(async({client,status:set,posts})=>{
 const flow=api.createFlow({client,getContext:context});await flow.load();set(status);const state=await flow.create(input());assert.equal(state.writePhase,status===503?'uncertain':'error');assert.doesNotMatch(state.writeMessage,/SECRET/);
 if(status===503){assert.equal(flow.newRecord(),false);await flow.create(input());assert.equal(posts(),1);}if([401,403,404].includes(status)){assert.equal(state.rows.length,0);assert.equal(state.phase,'error');}
}));
test('GET failures clear prior rows; successful POST with failed reread does not resubmit',()=>fixture(async({client,setRows,getStatus,posts})=>{
 setRows([record()]);const flow=api.createFlow({client,getContext:context});await flow.load();getStatus(503);const state=await flow.create(input());assert.equal(state.writePhase,'saved');assert.match(state.writeMessage,/已保存.*查詢失敗/);assert.equal(state.rows.length,0);await flow.create(input());assert.equal(posts(),1);
}));
test('validation rejects invalid dates, times, note lengths and enum values before HTTP',()=>{
 for(const patch of [{contactDate:'2026-02-30'},{contactDate:'0999-01-01'},{contactTime:''},{contactTime:'24:00'},{contactMethod:'PHONE'},{contactTarget:'bad'},{contactResult:'bad'},{note:' '},{note:'x'.repeat(501)}])assert.equal(api.validate({...input(),...patch}).ok,false);
});
test('disabled client, cross-case DTO, HTML and wrong success codes fail closed',async()=>{
 let called=0;await assert.rejects(api.createClient({cookieFetch:()=>called++}).list(id));assert.equal(called,0);
 for(const response of [new Response('<html>'),new Response(JSON.stringify([{...record(),createdAtUtc:'2026-02-30T00:00:00Z'}]),{headers:{'Content-Type':'application/json'}}),new Response(JSON.stringify([{...record(),caseId:actor}]),{headers:{'Content-Type':'application/json'}})])await assert.rejects(api.createClient({allowCandidateRequests:true,cookieFetch:async()=>response}).list(id));
 const client=api.createClient({allowCandidateRequests:true,cookieFetch:async()=>new Response(JSON.stringify(record()),{status:200,headers:{'Content-Type':'application/json'}})});await assert.rejects(client.create(id,api.validate(input()).value),e=>e.uncertain);
});
test('pending POST blocks duplicates, context change discards late results and plaintext notes',async()=>{
 let current=context(),finish,calls=0;const flow=api.createFlow({client:{list:async()=>[],create:()=>{calls++;return new Promise(r=>finish=r);}},getContext:()=>current});await flow.load();const pending=flow.create(input());await flow.create(input());assert.equal(calls,1);current=null;assert.equal(flow.snapshot().rows.length,0);finish(record());await pending;assert.equal(flow.snapshot().writePhase,'idle');
});
test('network write outcome is uncertain; refused GET never permits write',async()=>{
 let calls=0;const flow=api.createFlow({client:{list:async()=>{throw new api.ContactError(403);},create:async()=>calls++},getContext:context});await flow.load();await flow.create(input());assert.equal(calls,0);
 const other=api.createFlow({client:{list:async()=>[],create:async()=>{calls++;throw Error('SECRET');}},getContext:context});await other.load();assert.equal((await other.create(input())).writePhase,'uncertain');await other.create(input());assert.equal(calls,1);
});

test('contact controller is inert by default',()=>{
 const controller=require('../EarlyInterventionCare.Api/wwwroot/js/medical-contact-records-controller.js');
 assert.equal(typeof controller.attach({}).dispose,'function');
});
