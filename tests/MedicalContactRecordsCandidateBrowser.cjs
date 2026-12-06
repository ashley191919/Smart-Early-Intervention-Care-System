"use strict";
const assert=require('node:assert/strict'),run=require('./MedicalCandidateBrowser.cjs');
const id='20000000-0000-4000-8000-000000000001',actor='30000000-0000-4000-8000-000000000001';let rows=[],posts=0,status=201,getStatus=200;
const bootstrap=`(async()=>{for(const file of ['medical-api','medical-contact-records-api','medical-contact-records-controller'])await new Promise((r,j)=>{const s=document.createElement('script');s.src='/js/'+file+'.js';s.onload=r;s.onerror=j;document.head.append(s);});document.querySelector('[data-staff-protected]').hidden=false;document.querySelectorAll('.detail-tab-panel').forEach(x=>x.hidden=x.id!=='detail-panel-tracking');window.context={caseId:'${id}',role:'CASE_MANAGER',sessionKey:'mock-generation'};const client=MedicalContactRecordsCandidate.createClient({allowCandidateRequests:true,cookieFetch:(...a)=>fetch(...a)});window.controller=MedicalContactRecordsController.attach(document,{client,getContext:()=>window.context,enabled:true,pageSize:2});window.ready=true;})();`;
run({bootstrap,api:async(req,res,url)=>{assert.equal(url.pathname,`/api/cases/${id}/contact-records`);let body='';for await(const c of req)body+=c;
 if(req.method==='POST'){posts++;if(status===201){const row={contactRecordId:'40000000-0000-4000-8000-'+String(posts).padStart(12,'0'),caseId:id,...JSON.parse(body),createdByUserId:actor,updatedByUserId:actor,createdAtUtc:'2026-12-06T00:00:00Z',updatedAtUtc:'2026-12-06T00:00:00Z'};rows.unshift(row);}await new Promise(r=>setTimeout(r,80));res.writeHead(status,{'Content-Type':'application/json'});res.end(JSON.stringify(status===201?rows[0]:{message:'SECRET'}));}
 else{res.writeHead(getStatus,{'Content-Type':'application/json'});const page=+url.searchParams.get('page');res.end(JSON.stringify(getStatus===200?rows.slice((page-1)*2,page*2):{message:'SECRET'}));}
},run:async({cdp,origin})=>{
 for(const [width,height] of [[1440,900],[390,844]]){
  rows=[];status=201;getStatus=200;await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});await cdp.send('Page.navigate',{url:origin+'/case-detail.html'});await cdp.until("window.ready===true && !document.querySelector('#add-contact-record').disabled");
  assert.equal(await cdp.evaluate("document.querySelector('#detail-contact-timeline').children.length"),0);
  await cdp.evaluate("document.querySelector('#add-contact-record').click();document.querySelector('#contact-form').requestSubmit()");await cdp.until("!document.querySelector('#contactNote-error').hidden");
  await cdp.evaluate("document.querySelector('#contactDate').value='2026-12-06';document.querySelector('#contactTime').value='00:00';document.querySelector('#contactMethod').value='phone';document.querySelector('#contactTarget').value='primary-contact';document.querySelector('#contactResult').value='contacted';document.querySelector('#contactNote').value='<img src=x onerror=alert(1)>合成聯絡';['contactDate','contactTime','contactMethod','contactTarget','contactResult','contactNote'].forEach(id=>document.getElementById(id).dispatchEvent(new Event('input',{bubbles:true})))");
  const boundary=await cdp.evaluate("(()=>{const d=document.querySelector('#contact-modal'),r=d.getBoundingClientRect();return {left:r.left,right:r.right,top:r.top,bottom:r.bottom,width:document.documentElement.scrollWidth}})()");assert(boundary.left>=0&&boundary.right<=width&&boundary.top>=0&&boundary.bottom<=height+1&&boundary.width<=width);
  assert(await cdp.evaluate("[...document.querySelectorAll('#contact-form .contact-field-error')].every(e=>e.hidden)"));
  await cdp.evaluate("document.querySelector('#contact-form [type=submit]').scrollIntoView({block:'nearest'})");
  const submitBounds=await cdp.evaluate("(()=>{const r=document.querySelector('#contact-form [type=submit]').getBoundingClientRect();return {top:r.top,bottom:r.bottom}})()");assert(submitBounds.top>=0&&submitBounds.bottom<=height);
  await cdp.screenshot('contact-modal-'+width);const before=posts;
  await cdp.evaluate("document.querySelector('#contact-form').requestSubmit();document.querySelector('#contact-form').requestSubmit()");await cdp.until("document.querySelector('#contact-success').textContent.includes('並已重新查詢')");assert.equal(posts,before+1);
  assert.equal(await cdp.evaluate("document.querySelector('#detail-contact-timeline img')"),null);
  await cdp.screenshot('contact-saved-'+width);
  // Reload reads server-owned mock records, without a second POST.
  await cdp.send('Page.navigate',{url:origin+'/case-detail.html'});await cdp.until("window.ready===true && document.querySelector('#detail-contact-timeline').children.length===1");assert.equal(posts,before+1);
  rows=[rows[0],{...rows[0],contactRecordId:actor},{...rows[0],contactRecordId:id}];await cdp.evaluate('window.controller.reload()');await cdp.until("document.querySelector('#detail-contact-timeline').children.length===2");
  await cdp.evaluate("[...document.querySelectorAll('.parent-binding-actions button')].find(b=>b.textContent==='下一頁').click()");await cdp.until("document.querySelector('#detail-contact-timeline').children.length===1");
  getStatus=503;await cdp.evaluate('window.controller.reload()');await cdp.until("document.querySelector('#detail-contact-timeline').children.length===0");
  await cdp.evaluate("window.context=null;document.dispatchEvent(new Event('staff-permissions-changed'))");assert(await cdp.evaluate("document.querySelector('#add-contact-record').disabled"));
 }
}}).catch(e=>{console.error(e);process.exitCode=1;});
