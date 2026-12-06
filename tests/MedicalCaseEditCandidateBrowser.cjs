"use strict";
const assert=require('node:assert/strict'),run=require('./MedicalCandidateBrowser.cjs');
const {records}=require('./MedicalCaseFixtures.cjs');let row={...records[0],nationalId:null,address:null},status=200,puts=0;
const bootstrap=`(async()=>{for(const file of ['medical-api','medical-case-edit-api','medical-case-edit-controller'])await new Promise((r,j)=>{const s=document.createElement('script');s.src='/js/'+file+'.js';s.onload=r;s.onerror=j;document.head.append(s);});document.querySelector('[data-staff-protected]').hidden=false;window.context={caseId:'${row.caseId}',role:'CASE_MANAGER',sessionKey:'mock-generation'};const client=MedicalCaseEditCandidate.createClient({allowCandidateRequests:true,cookieFetch:(...a)=>fetch(...a)});window.controller=MedicalCaseEditController.attach(document,{client,getContext:()=>window.context,today:()=> '2026-12-06',enabled:true});window.ready=true;})();`;
run({page:'case-edit.html',bootstrap,api:async(req,res,url)=>{assert.equal(url.pathname,'/api/cases/'+row.caseId);let body='';for await(const c of req)body+=c;
 if(req.method==='PUT'){puts++;assert.equal(JSON.parse(body).caseStatus,undefined);if(status===200)row={...row,...JSON.parse(body),revision:row.revision+1};await new Promise(r=>setTimeout(r,80));}
 res.writeHead(req.method==='PUT'?status:200,{'Content-Type':'application/json'});res.end(JSON.stringify(req.method==='PUT'&&status!==200?{message:'SECRET'}:row));
},run:async({cdp,origin})=>{
 for(const [width,height] of [[1440,900],[390,844]]){
  row={...records[0],nationalId:null,address:null};status=200;
  await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});await cdp.send('Page.navigate',{url:origin+'/case-edit.html'});await cdp.until("window.ready===true && !document.querySelector('#edit-case-submit').disabled");
  assert.equal(await cdp.evaluate("document.querySelector('#nationalId').value"),'');assert.equal(await cdp.evaluate("document.querySelector('#address').value"),'');
  assert(await cdp.evaluate("['contactName','phone','status','priority'].every(id=>document.getElementById(id).disabled)"));
  await cdp.evaluate("document.querySelector('#childName').focus();document.querySelector('#childName').dispatchEvent(new Event('input',{bubbles:true}))");assert.equal(await cdp.evaluate('document.activeElement.id'),'childName');
  const before=puts;await cdp.evaluate("document.querySelector('#case-edit-form').requestSubmit()");await cdp.until("!document.querySelector('#nationalId-error').hidden");assert.equal(puts,before);
  await cdp.evaluate("document.querySelector('#nationalId').value='A123456789';document.querySelector('#childName').value='合成編輯';document.querySelector('#case-edit-form').requestSubmit();document.querySelector('#case-edit-form').requestSubmit()");
  await cdp.until("document.querySelector('#case-edit-feedback').textContent.includes('服務確認')");assert.equal(puts,before+1);assert.equal(row.address,null);
  await cdp.evaluate("document.querySelector('#edit-case-submit').scrollIntoView({block:'nearest'})");
  const buttons=await cdp.evaluate("(()=>{const r=document.querySelector('#edit-case-submit').getBoundingClientRect();return {top:r.top,bottom:r.bottom}})()");assert(buttons.top>=0&&buttons.bottom<=height);
  await cdp.screenshot('edit-saved-'+width);assert(await cdp.evaluate('document.documentElement.scrollWidth<=innerWidth'));
  // Explicit re-read, then conflict retains typed input and locks another save.
  await cdp.evaluate('window.controller.reload()');await cdp.until("!document.querySelector('#edit-case-submit').disabled");status=409;
  await cdp.evaluate("document.querySelector('#childName').value='保留輸入';document.querySelector('#case-edit-form').requestSubmit()");await cdp.until("document.querySelector('#case-edit-feedback').textContent.includes('資料已更新')");
  assert.equal(await cdp.evaluate("document.querySelector('#childName').value"),'保留輸入');assert(await cdp.evaluate("document.querySelector('#edit-case-submit').disabled"));
  await cdp.evaluate("window.context=null;document.dispatchEvent(new Event('staff-permissions-changed'))");assert(await cdp.evaluate("document.querySelector('#case-edit-form').hidden"));assert.equal(await cdp.evaluate("document.querySelector('#childName').value"),'');
 }
}}).catch(e=>{console.error(e);process.exitCode=1;});
