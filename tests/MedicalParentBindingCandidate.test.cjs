"use strict";
const {test}=require('node:test'), assert=require('node:assert/strict'), http=require('node:http');
const candidate=require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-binding-api.js');
const binding=require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-binding.js');
const fs=require('node:fs'), path=require('node:path');
const caseId='10000000-0000-4000-8000-000000000001', guardianId='20000000-0000-4000-8000-000000000001';
const now=Date.parse('2026-12-04T00:00:00Z');
const wire=()=>({invitationId:'30000000-0000-4000-8000-000000000001',invitationCode:'A'.repeat(32),expiresAtUtc:'2026-12-04T01:00:00Z'});
const context=()=>({caseId,guardianId,role:'CASE_MANAGER',sessionKey:'synthetic-session-generation'});
async function fixture(run){
 let status=200,body=wire(),count=0,seen=[];
 const server=http.createServer((req,res)=>{if(req.url.endsWith('/invitation-eligibility')){res.writeHead(200,{'Content-Type':'application/json'});res.end(JSON.stringify({canIssue:true,reason:null,activeInvitationExpiresAtUtc:null}));return;}count++;seen.push({url:req.url,method:req.method,accept:req.headers.accept});
 res.writeHead(status,{'Content-Type':'application/json'});res.end(JSON.stringify(body));});
 await new Promise(r=>server.listen(0,'127.0.0.1',r));
 try {const client=candidate.createCandidateClient({allowCandidateRequests:true,now:()=>now,
 cookieFetch:(url,options)=>fetch('http://127.0.0.1:'+server.address().port+url,options)});
 await run({client,change:(s,b)=>{status=s;body=b;},count:()=>count,seen});}
 finally {server.closeAllConnections();await new Promise(r=>server.close(r));}
}
test('candidate disabled by default and rejects invalid request IDs without transport',async()=>{
 let calls=0;const cookieFetch=()=>{calls++;};
 await assert.rejects(candidate.createCandidateClient({cookieFetch}).issue(caseId,guardianId),{code:'CONTRACT_NOT_CONFIRMED'});
 await assert.rejects(candidate.createCandidateClient({cookieFetch,allowCandidateRequests:true}).issue('../bad',guardianId),{code:'INVALID_INPUT'});
 assert.equal(calls,0);
});
test('Mock HTTP POST maps invitationCode to scoped code, expiry and copy without inferring binding',()=>fixture(async({client,seen,count})=>{
 const flow=candidate.createFlow({client,getContext:context});
 const state=await flow.issue();assert.equal(state.phase,'ready');assert.equal(state.bindingStatus,undefined);
 assert.equal(state.invitation.code,wire().invitationCode);assert.equal(state.invitation.invitationCode,undefined);
 assert.equal(state.invitation.expiresAt,wire().expiresAtUtc);
 assert.equal(binding.present(state,now).status,'暫時無法查詢');assert.equal(binding.present(state,now).canGenerate,false);
 const copied=[];assert.match(await binding.copyCode(()=>flow.snapshot(),{writeText:async c=>copied.push(c)},()=>now),/已複製/);
 assert.deepEqual(copied,[wire().invitationCode]);
 await flow.issue();assert.equal(count(),1);
 assert.deepEqual(seen,[{method:'POST',url:`/api/cases/${caseId}/guardians/${guardianId}/invitations`,accept:'application/json'}]);
 assert.equal(binding.present(state,now+3600000).code,null);
 assert.match(await binding.copyCode(()=>state,{writeText:async()=>assert.fail('expired copy')},()=>now+3600000),/沒有可複製/);
}));
for(const status of [401,403,404,409,429,503]) test('Mock HTTP '+status+' clears code and hides server details',()=>fixture(async({client,change,count})=>{
 change(status,{code:'INVITATION_ALREADY_ACTIVE',message:'SECRET-INTERNAL'});
 const flow=candidate.createFlow({client,getContext:context}),state=await flow.issue();
 assert.equal(state.errorStatus,status);assert.equal(state.invitation,null);assert.doesNotMatch(state.message,/SECRET/);
 assert.equal(binding.present(state,now).code,null);
 if(status===409||status===503){await flow.issue();assert.equal(count(),1);}
}));
test('malformed, missing, expired and wrong candidate responses fail closed',async()=>{
 for(const body of [{}, {...wire(),invitationCode:'bad'}, {...wire(),invitationId:caseId+'/'},
 {...wire(),expiresAtUtc:null},{...wire(),expiresAtUtc:'2026-12-03T01:00:00Z'}, {...wire(),expiresAtUtc:'not-a-date'},{...wire(),expiresAtUtc:'2027-02-30T01:00:00Z'}]){
 const client=candidate.createCandidateClient({allowCandidateRequests:true,now:()=>now,cookieFetch:async p=>p.endsWith('/invitation-eligibility')?Response.json({canIssue:true,reason:null,activeInvitationExpiresAtUtc:null}):new Response(JSON.stringify(body),{headers:{'Content-Type':'application/json'}})});
 await assert.rejects(client.issue(caseId,guardianId),{code:'INVALID_RESPONSE',uncertain:true});
 }
});
test('HTML, broken JSON and noncandidate success are never treated as issuance',async()=>{
 for(const response of [new Response('<html>login</html>',{headers:{'Content-Type':'text/html'}}),
 new Response('{',{headers:{'Content-Type':'application/json'}}),new Response(JSON.stringify(wire()),{status:201})]){
 const client=candidate.createCandidateClient({allowCandidateRequests:true,cookieFetch:async p=>p.endsWith('/invitation-eligibility')?Response.json({canIssue:true,reason:null,activeInvitationExpiresAtUtc:null}):response});
 await assert.rejects(client.issue(caseId,guardianId),e=>e.uncertain===true);
 }
});
test('network outcome unknown prevents automatic retry',async()=>{
 let calls=0;const client=candidate.createCandidateClient({allowCandidateRequests:true,cookieFetch:async p=>{if(p.endsWith('/invitation-eligibility'))return Response.json({canIssue:true,reason:null,activeInvitationExpiresAtUtc:null});calls++;throw Error('SECRET');}});
 const flow=candidate.createFlow({client,getContext:context});
 assert.equal((await flow.issue()).uncertain,true);await flow.issue();assert.equal(calls,1);
});
test('one pending request; changing case, guardian, session or role discards late response',async()=>{
 for(const patch of [{caseId:guardianId},{guardianId:caseId},{sessionKey:'another-session'},{role:'MEDICAL_STAFF'}]){
 let current=context(),finish,calls=0;
 const client={issue:()=>{calls++;return new Promise(r=>finish=r);}};
 const flow=candidate.createFlow({client,getContext:()=>current});
 const pending=flow.issue();assert.equal((await flow.issue()).phase,'loading');assert.equal(calls,1);
 current={...current,...patch};finish(candidate.adaptResponse(wire(),caseId,guardianId,now));await pending;
 assert.equal(flow.snapshot().invitation,null);
 }
});
test('session invalidation removes a previously issued code; no context cannot send',async()=>{
 let current=context(),calls=0;
 const flow=candidate.createFlow({client:{issue:async()=>{calls++;return candidate.adaptResponse(wire(),caseId,guardianId,now);}},getContext:()=>current});
 await flow.issue();current=null;assert.equal(flow.snapshot().invitation,null);await flow.issue();assert.equal(calls,1);
});
test('product pages load the confirmed consumer; default card remains disabled',()=>{
 for(const file of ['case-detail.html','case-detail-empty.html'])
 assert.match(fs.readFileSync(path.join(__dirname,'../EarlyInterventionCare.Api/wwwroot',file),'utf8'),/medical-parent-binding-api/);
 assert.equal(binding.present().canGenerate,false);
});

test('unexpected source failure remains uncertain and never retries',async()=>{
 let calls=0;
 const flow=candidate.createFlow({client:{issue:async()=>{calls++;throw Error('SECRET');}},getContext:context});
 const state=await flow.issue();assert.equal(state.uncertain,true);assert.doesNotMatch(state.message,/SECRET/);
 await flow.issue();assert.equal(calls,1);
});

test('official primary binding status validates all three states and never issues an invitation',async()=>{
 const api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-binding-api.js');
 const caseId='20000000-0000-4000-8000-000000000001',guardianId='30000000-0000-4000-8000-000000000001';
 for(const bindingStatus of ['BOUND','UNBOUND','NO_PRIMARY_CONTACT']){
  const client=api.createCandidateClient({allowCandidateRequests:true,cookieFetch:async(p,o)=>{
   assert.equal(p,`/api/cases/${caseId}/parent-binding-status`);assert.equal(o.method,'GET');
   return Response.json({caseId,primaryGuardianId:bindingStatus==='NO_PRIMARY_CONTACT'?null:guardianId,bindingStatus});
  }});assert.equal((await client.status(caseId)).bindingStatus,bindingStatus);
 }
 const client=api.createCandidateClient({allowCandidateRequests:true,cookieFetch:async()=>Response.json({caseId,primaryGuardianId:null,bindingStatus:'BOUND'})});
 await assert.rejects(client.status(caseId));
});
