'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict');
const editor=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-edit-save.js'),edit=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-edit-api.js'),status=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-status.js'),fixture=require('./MedicalCaseEditFixture.cjs');
async function setup(options={}){
 const f=fixture.create(options);let flow,scope={caseId:f.record.caseId,role:options.role||'CASE_MANAGER',sessionKey:'isolated-session',permissions:f.permissions};
 let dropped=false;const cookieFetch=async(p,o={})=>{const url=new URL(p,'http://isolated'),r=f.respond(url.pathname,o.method||'GET',o.body?JSON.parse(o.body):null,url.searchParams);if(!dropped&&o.method===options.dropResponse){dropped=true;throw Error('response lost after commit');}return Response.json(r.body,{status:r.status});};
 const client=edit.createClient({allowCandidateRequests:true,cookieFetch,onConfirmedSave:()=>flow.confirmBasicSave()});
 flow=editor.createFlow({client,statusClient:status.createClient({enabled:true,cookieFetch}),getContext:()=>scope,today:()=> '2026-12-10'});
 await flow.load();return {...f,flow,revoke:()=>scope=null,writes:()=>f.calls.filter(c=>['PUT','PATCH'].includes(c.method)),input:patch=>({...flow.snapshot().values,...patch})};
}
test('no changes never writes; basic-only uses exact formal PUT and fresh revision',async()=>{
 const f=await setup();await f.flow.save(f.input());assert.equal(f.writes().length,0);
 const state=await f.flow.save(f.input({childName:'修改姓名',primaryContact:null,priority:'high'}));
 assert.equal(state.results.basic.kind,'saved');assert.equal(state.results.status.kind,'unchanged');assert.equal(state.dto.revision,8);
 assert.deepEqual(Object.keys(f.writes()[0].body).sort(),['address','birthDate','childName','revision','sex']);assert.equal(f.record.primaryContact.phone,'0912000000');
 await f.flow.save(state.values);assert.equal(f.writes().length,1);
});
test('status-only uses PATCH with null optional reason, preserving history and basic data',async()=>{
 const f=await setup(),state=await f.flow.save(f.input({caseStatus:'TO_CONTACT'}));
 assert.deepEqual(f.writes().map(c=>c.method),['PATCH']);assert.deepEqual(f.writes()[0].body,{newStatus:'TO_CONTACT',reason:null});assert.equal(f.history[0].newStatus,'TO_CONTACT');assert.equal(state.results.status.kind,'saved');
 await f.flow.save(state.values);assert.equal(f.writes().length,1);
});
test('both changes are sequential independent operations; confirmed parts never repeat',async()=>{
 const f=await setup(),state=await f.flow.save(f.input({childName:'兩項修改',caseStatus:'TO_CONTACT'}));
 assert.deepEqual(f.writes().map(c=>c.method),['PUT','PATCH']);assert.equal(state.results.basic.kind,'saved');assert.equal(state.results.status.kind,'saved');assert.equal(state.dto.revision,8);
 await f.flow.save(state.values);assert.equal(f.writes().length,2);
});
test('PUT success PATCH 400: retry only the failed PATCH',async()=>{
 const f=await setup();f.setPatch(400);let state=await f.flow.save(f.input({childName:'基本成功',caseStatus:'TO_CONTACT'}));
 assert.equal(state.results.basic.kind,'saved');assert.equal(state.results.status.kind,'failed');assert.equal(state.values.caseStatus,'TO_CONTACT');assert.equal(state.recovery,false);
 f.setPatch(0);state=await f.flow.save(state.values);assert.deepEqual(f.writes().map(c=>c.method),['PUT','PATCH','PATCH']);assert.equal(state.results.status.kind,'saved');
});
test('PUT 400 PATCH success: preserve failed basic draft and retry only PUT',async()=>{
 const f=await setup();f.setPut(400);let state=await f.flow.save(f.input({childName:'保留未存輸入',caseStatus:'TO_CONTACT'}));
 assert.equal(state.results.basic.kind,'failed');assert.equal(state.results.status.kind,'saved');assert.equal(state.values.childName,'保留未存輸入');assert.equal(state.recovery,false);
 f.setPut(0);state=await f.flow.save(state.values);assert.deepEqual(f.writes().map(c=>c.method),['PUT','PATCH','PUT']);assert.equal(state.results.basic.kind,'saved');assert.equal(f.writes().at(-1).body.revision,7);
});
for(const operation of ['PUT','PATCH'])test(operation+' conflict requires explicit read, never resubmits confirmed changes',async()=>{
 const f=await setup();if(operation==='PUT'){f.record.revision=12;}else f.setPatch(409);
 let state=await f.flow.save(f.input({childName:'衝突保留',caseStatus:'TO_CONTACT'}));assert.equal(state.recovery,true);
 const count=f.writes().length;await f.flow.save(state.values);assert.equal(f.writes().length,count);
 f.setPatch(0);state=await f.flow.recover();assert.equal(f.writes().length,count);assert.equal(state.dto.revision,operation==='PUT'?12:8);
 await f.flow.save(state.values);assert.equal(f.writes().length,count);
});
test('confirmed PUT failed requery is saved, status remains unsent; recovery reads only',async()=>{
 const f=await setup();f.setGet(503);let state=await f.flow.save(f.input({childName:'已存待查',caseStatus:'TO_CONTACT'}));
 assert.equal(state.results.basic.kind,'saved');assert.equal(state.results.status.kind,'pending');assert.equal(state.recovery,true);assert.deepEqual(f.writes().map(c=>c.method),['PUT']);
 f.setGet(0);state=await f.flow.recover();assert.equal(state.dto.childName,'已存待查');assert.equal(f.writes().length,1);
});
test('uncertain PATCH is never retried before explicit requery',async()=>{
 const f=await setup();f.setPatch(503);let state=await f.flow.save(f.input({childName:'已存',caseStatus:'TO_CONTACT'}));assert.equal(state.results.basic.kind,'saved');assert.equal(state.results.status.kind,'uncertain');assert.equal(state.recovery,true);
 await f.flow.save(state.values);assert.equal(f.writes().length,2);f.setPatch(0);await f.flow.recover();assert.equal(f.writes().length,2);
});
test('six status codes, automatic transitions, role and permission guards remain enforced',async()=>{
 for(const current of Object.keys(status.labels)){
  const f=await setup({status:current}),target=status.targets[current];
  if(target){const state=await f.flow.save(f.input({caseStatus:target}));assert.equal(state.results.status.kind,'saved');}
  else {const state=await f.flow.save(f.input({caseStatus:current==='COMPLETED'?'NEW':'FORM_COMPLETED'}));assert.ok(state.errors.status);assert.equal(f.writes().length,0);}
 }
 const f=await setup({statusWrite:false});assert.ok((await f.flow.save(f.input({caseStatus:'TO_CONTACT'}))).errors.status);assert.equal(f.writes().length,0);
 const other=await setup({role:'MEDICAL_STAFF'});assert.equal(other.flow.snapshot().dto,null);assert.equal(other.writes().length,0);
});
test('validation prevents both writes and stale identity cannot write again',async()=>{
 const f=await setup();assert.ok((await f.flow.save(f.input({childName:'',caseStatus:'TO_CONTACT'}))).errors.childName);assert.equal(f.writes().length,0);f.revoke();assert.equal(f.flow.snapshot().dto,null);await f.flow.save({});assert.equal(f.writes().length,0);
});

for(const operation of ['PUT','PATCH'])test(operation+' applied but response lost: requery reconciles without duplicate write',async()=>{
 const f=await setup({dropResponse:operation});const state=await f.flow.save(f.input(operation==='PUT'?{childName:'提交後斷線'}:{caseStatus:'TO_CONTACT'}));
 assert.equal(state.results[operation==='PUT'?'basic':'status'].kind,'uncertain');assert.equal(state.recovery,true);
 const count=f.writes().length;await f.flow.save(state.values);assert.equal(f.writes().length,count);
 const loaded=await f.flow.recover();assert.equal(loaded.recovery,false);await f.flow.save(loaded.values);assert.equal(f.writes().length,count);
});
test('double submit cannot duplicate operations; identity change discards an in-flight result',async()=>{
 const f=await setup(),input=f.input({childName:'雙送保護',caseStatus:'TO_CONTACT'});const first=f.flow.save(input);await f.flow.save(input);await first;assert.deepEqual(f.writes().map(c=>c.method),['PUT','PATCH']);
 const other=await setup(),pending=other.flow.save(other.input({childName:'身分變更',caseStatus:'TO_CONTACT'}));other.revoke();await pending;assert.equal(other.flow.snapshot().dto,null);assert.ok(!other.writes().some(c=>c.method==='PATCH'));
});
test('automatic status advancement during PUT stops an obsolete manual PATCH',async()=>{
 const f=await setup();f.record.caseStatus='WAITING_FORM';const state=await f.flow.save(f.input({childName:'更新基本資料',caseStatus:'TO_CONTACT'}));
 assert.equal(state.results.basic.kind,'saved');assert.equal(state.results.status.kind,'conflict');assert.equal(state.recovery,true);assert.deepEqual(f.writes().map(c=>c.method),['PUT']);
});

test('a concurrent status update during a basic-only save refreshes its unchanged selection',async()=>{
 const f=await setup();f.record.caseStatus='TO_CONTACT';const state=await f.flow.save(f.input({childName:'只改基本'}));
 assert.equal(state.values.caseStatus,'TO_CONTACT');assert.equal(state.results.status.kind,'unchanged');await f.flow.save(state.values);assert.deepEqual(f.writes().map(c=>c.method),['PUT']);
});
