"use strict";
const assert=require('node:assert/strict');
const run=require('./MedicalCandidateBrowser.cjs');
const id='10000000-0000-4000-8000-000000000001', guardian='20000000-0000-4000-8000-000000000001';
let status=200,requests=0;
const bootstrap=`
(async()=>{
 for(const file of ['medical-parent-binding','medical-parent-binding-api','medical-parent-binding-controller']) {
  await new Promise((r,j)=>{const s=document.createElement('script');s.src='/js/'+file+'.js';s.onload=r;s.onerror=j;document.head.append(s);});
 }
 window.context={caseId:'${id}',guardianId:'${guardian}',role:'CASE_MANAGER',sessionKey:'mock-session-generation'};
 window.copied=[];Object.defineProperty(navigator,'clipboard',{value:{writeText:async code=>window.copied.push(code)},configurable:true});
 window.clock=Date.now();
 const card=MedicalParentBinding.mount(document.querySelector('#parent-binding-slot'));
 const client=MedicalParentBindingCandidate.createCandidateClient({allowCandidateRequests:true,cookieFetch:(...a)=>fetch(...a)});
 window.controller=MedicalParentBindingController.attach(card,{client,getContext:()=>window.context,enabled:true,now:()=>window.clock,intervalMs:30});
 window.ready=true;
})();`;
run({bootstrap,api:async(req,res,url)=>{
 assert.equal(url.pathname,`/api/cases/${id}/guardians/${guardian}/invitations`);assert.equal(req.method,'POST');requests++;
 await new Promise(r=>setTimeout(r,80));res.writeHead(status,{'Content-Type':'application/json'});
 res.end(JSON.stringify(status===200?{invitationId:guardian,invitationCode:'A'.repeat(32),expiresAtUtc:new Date(Date.now()+60000).toISOString()}:{message:'SECRET'}));
},run:async({cdp,origin})=>{
 for(const [width,height] of [[1440,900],[390,844]]){
  status=200;await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});
  await cdp.send('Page.navigate',{url:origin+'/case-detail.html'});await cdp.until('window.ready===true');
  await cdp.evaluate("document.querySelector('[data-staff-protected]').hidden=false;document.querySelector('.parent-binding-panel').scrollIntoView({block:'nearest'});document.querySelector('.parent-binding-actions button').click();document.querySelector('.parent-binding-actions button').click()");
  const start=requests;await cdp.until("document.querySelector('.parent-binding-panel').textContent.includes('AAAAAAAA')");assert.equal(requests,start);
  await cdp.evaluate("document.querySelectorAll('.parent-binding-actions button')[1].click()");await cdp.until('window.copied.length===1');
  assert.equal(await cdp.evaluate("document.querySelector('.parent-binding-panel dl dd').textContent"),'暫時無法查詢');
  await cdp.screenshot('binding-success-'+width);
  await cdp.evaluate('window.clock+=120000');await cdp.until("document.querySelector('.parent-binding-feedback').textContent.includes('已過期')");
  assert(await cdp.evaluate("document.querySelectorAll('.parent-binding-actions button')[1].disabled"));
  for(const patch of ["window.context={...window.context,caseId:'30000000-0000-4000-8000-000000000001'}",'window.context=null']) {
   await cdp.evaluate(patch+";window.dispatchEvent(new Event('medical-case-context-changed'))");
   assert.equal(await cdp.evaluate("document.querySelector('.parent-binding-panel').textContent.includes('AAAAAAAA')"),false);
  }
  const size=await cdp.evaluate('({width:innerWidth,documentWidth:document.documentElement.scrollWidth})');assert(size.documentWidth<=width);
 }
 for(const error of [409,401,403,503]){
  status=error;await cdp.send('Page.navigate',{url:origin+'/case-detail.html'});await cdp.until('window.ready===true');
  const before=requests;await cdp.evaluate("document.querySelector('.parent-binding-actions button').click()");
  await cdp.until("!document.querySelector('.parent-binding-feedback').textContent.includes('查詢中') && document.querySelector('.parent-binding-feedback').textContent.includes('"+(error===401?'重新登入':error===403?'權限':error===409?'已有有效':'暫時')+"')");
  assert.equal(requests,before+1);assert.equal(await cdp.evaluate("document.querySelector('.parent-binding-panel').textContent.includes('SECRET')"),false);
  if(error===409||error===503){await cdp.evaluate("document.querySelector('.parent-binding-actions button').click()");assert.equal(requests,before+1);}
 }
 // Reload never restores the plaintext or automatically creates another invitation.
 const before=requests;await cdp.send('Page.navigate',{url:origin+'/case-detail.html'});await cdp.until('window.ready===true');
 assert.equal(requests,before);assert.equal(await cdp.evaluate("document.querySelector('.parent-binding-panel').textContent.includes('AAAAAAAA')"),false);
}}).catch(e=>{console.error(e);process.exitCode=1;});
