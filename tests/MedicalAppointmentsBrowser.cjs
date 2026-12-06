"use strict";
// Invoked with appointments, follow-up-tasks or status; shared isolated runner only, no product API host.
const assert=require('node:assert/strict'),run=require('./MedicalCandidateBrowser.cjs'),f=require('./MedicalOperationFixture.cjs');
const kind='appointments';if(!['appointments','follow-up-tasks','status'].includes(kind))throw Error('Select one module');
const moduleName={appointments:'medical-appointments','follow-up-tasks':'medical-follow-up-tasks',status:'medical-case-status'}[kind],globalName={appointments:'MedicalAppointments','follow-up-tasks':'MedicalFollowUpTasks',status:'MedicalCaseStatus'}[kind],state=f.setup(kind);
const bootstrap=`(async()=>{for(const f of ['medical-api','medical-case-operation-core','${moduleName}','${moduleName}-controller'])await new Promise((r,j)=>{const s=document.createElement('script');s.src='/js/'+f+'.js';s.onload=r;s.onerror=j;document.head.append(s);});document.querySelector('[data-staff-protected]').hidden=false;document.querySelectorAll('.detail-tab-panel').forEach(e=>e.hidden=false);window.context={caseId:'${f.id}',role:'CASE_MANAGER',sessionKey:'mock-generation',permissions:[${globalName}.readPermission,${globalName}.writePermission]};const client=${globalName}.createClient({enabled:true,cookieFetch:(...a)=>fetch(...a),today:()=> '2026-12-06'});window.controller=${globalName}Controller.attach(${kind==='status'?"document.querySelector('#detail-panel-basic')":"document"},{client,getContext:()=>window.context,enabled:true});window.ready=true;})();`;
run({bootstrap,api:state.handler,run:async({cdp,origin})=>{
 for(const [width,height]of [[1440,900],[390,844]]){
  await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});await cdp.send('Page.navigate',{url:origin+'/case-detail.html'});await cdp.until('window.ready===true');
   // Prior iteration may retain cancelled appointments, which are valid readable history.
   await cdp.until("!document.querySelector('#add-appointment').disabled");await cdp.evaluate("document.querySelector('#add-appointment').click();document.querySelector('#assessmentDate').value='2026-12-07';document.querySelector('#assessmentTime').value='09:00';document.querySelector('#assessmentType').value='initial';document.querySelector('#appointmentNote').value='合成預約';document.querySelector('#appointment-save').scrollIntoView({block:'nearest'})");
   await bounds(cdp,'#appointment-modal',width,height);await cdp.screenshot('appointment-modal-'+width);const before=state.writes();await cdp.evaluate("document.querySelector('#appointment-form').requestSubmit();document.querySelector('#appointment-form').requestSubmit()");await cdp.until("document.querySelector('#appointment-feedback').textContent.includes('並已重新載入')");assert.equal(state.writes(),before+1);
   await cdp.evaluate("document.querySelector('#edit-appointment').click();document.querySelector('#assessmentTime').value='10:30';document.querySelector('#appointment-form').requestSubmit()");await cdp.until("document.querySelector('#appointment-time').textContent==='10:30'");
   await cdp.evaluate("document.querySelector('#cancel-appointment').click();document.querySelector('#appointment-cancel-confirm').click()");await cdp.until("!document.querySelector('#appointment-inactive-note').hidden");assert(await cdp.evaluate("document.querySelector('#appointment-history-list').children.length>=3"));
  if(kind==='status')await cdp.evaluate("document.querySelector('[aria-label=個案狀態管理]').scrollIntoView({block:'nearest'})");
  assert(await cdp.evaluate('document.documentElement.scrollWidth<=innerWidth'));await cdp.screenshot(kind+'-saved-'+width);
  await cdp.evaluate("window.context=null;document.dispatchEvent(new Event('staff-permissions-changed'))");
  if(kind==='appointments')assert.equal(await cdp.evaluate("document.querySelector('#appointment-history-list').children.length"),0);
  if(kind==='follow-up-tasks')assert.equal(await cdp.evaluate("document.querySelector('#case-todo-list').children.length"),0);
  if(kind==='status')assert.equal(await cdp.evaluate("document.querySelector('[aria-label=個案狀態管理] ol').children.length"),0);
 }
}}).catch(e=>{console.error(e);process.exitCode=1;});
async function bounds(cdp,selector,width,height){const value=await cdp.evaluate(`(()=>{const r=document.querySelector('${selector}').getBoundingClientRect();return {left:r.left,right:r.right,top:r.top,bottom:r.bottom}})()`);assert(value.left>=0&&value.right<=width&&value.top>=0&&value.bottom<=height+1);}
