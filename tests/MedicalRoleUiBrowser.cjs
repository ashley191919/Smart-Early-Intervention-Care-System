'use strict';
// Isolated role presentation checks against real frontend assets. No API host, shared data, or database.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright');
const assert=require('node:assert/strict'),path=require('node:path');
const base=require('./MedicalFinalWiringFixture.cjs'),tracking=require('./MedicalTrackingFixture.cjs');
let passed=0;const check=(value,label)=>{assert.ok(value,label);passed++;};
const roles=[{role:'CASE_MANAGER',displayName:'合成個管師',professionalType:null,title:'個案管理師'},{role:'MEDICAL_STAFF',displayName:'合成醫師',professionalType:'DOCTOR',title:'醫師'},{role:'MEDICAL_STAFF',displayName:'合成治療師',professionalType:'THERAPIST',title:'治療師'}];
async function setup(browser,viewport,actor){
 const permissions=[...base.all,'case.dashboard.read','case.contact_record.read','case.appointment.read','case.follow_up_task.read'];
 const x=await base.setup(browser,viewport,permissions),identity={...actor},records=tracking.create(),requests=[];let issued=false;
 await x.page.route('**/api/**',async route=>{
  const req=route.request(),url=new URL(req.url()),p=url.pathname,method=req.method();requests.push({p,method});
  const json=(v,status=200)=>route.fulfill({status,contentType:'application/json',body:JSON.stringify(v)});
  if(p==='/api/auth/me')return json({userId:'30000000-0000-4000-8000-000000000001',username:'opaque-account',permissions,...identity});
  if(p==='/api/auth/logout')return route.fulfill({status:204});
  if(p.endsWith('/parent-binding-status'))return json({caseId:x.id,primaryGuardianId:'30000000-0000-4000-8000-000000000001',bindingStatus:'UNBOUND'});
  if(p.endsWith('/invitation-eligibility'))return json({canIssue:!issued,reason:issued?'INVITATION_ALREADY_ACTIVE':null,activeInvitationExpiresAtUtc:issued?'2099-12-12T00:00:00Z':null});
  if(p.endsWith('/invitations')){check(req.headers()['x-earlycare-csrf']==='isolated-final-csrf','existing invitation CSRF');issued=true;return json({invitationId:'80000000-0000-4000-8000-000000000001',invitationCode:'A'.repeat(32),expiresAtUtc:'2099-12-12T00:00:00Z'});}
  if(p.endsWith('/appointments/current'))return json({appointment:null});
  if(p.includes('/follow-up-tasks/by-source/'))return json({followUpTask:null});
  if(/\/(contact-records|appointments|follow-up-tasks)$/.test(p)){const v=records.respond(p,method,req.postDataJSON(),url.searchParams);return json(v.body,v.status);}
  if(p==='/api/cases/search')return json({items:[records.record],page:1,pageSize:+url.searchParams.get('pageSize'),totalCount:1});
  return route.fallback();
 });
 return {...x,identity,requests};
}
async function header(x,expected){const p=x.page;await p.waitForFunction(()=>document.querySelector('.staff-details small')?.textContent!== '個案管理師'||window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER');
 check(await p.locator('.staff-details strong').textContent()===(expected.displayName||'醫療人員'),'header authenticated name');
 check(await p.locator('.staff-details small').textContent()===expected.title,'header professional title');
 const label=(expected.displayName||'醫療人員')+'，'+expected.title;
 check(await p.locator('#staff-user-toggle').getAttribute('aria-label')==='開啟使用者選單：'+label,'menu accessible name');
 await p.locator('#staff-user-toggle').click();check(await p.locator('#staff-user-toggle').getAttribute('aria-label')==='關閉使用者選單：'+label,'open menu accessible name');
 const b=await p.locator('#staff-user-panel').boundingBox(),v=p.viewportSize();check(b.x>=0&&b.y>=0&&b.x+b.width<=v.width+1&&b.y+b.height<=v.height+1,'user menu bounds');await p.keyboard.press('Escape');
 check(await p.locator('#staff-user-toggle').getAttribute('aria-label')==='開啟使用者選單：'+label,'closed menu accessible name');
}
async function bounds(page){const m=await page.evaluate(()=>{const main=document.querySelector('main'),top=document.querySelector('.topbar').getBoundingClientRect();return {w:innerWidth,h:innerHeight,dw:document.documentElement.scrollWidth,dh:document.documentElement.scrollHeight,main:main?{w:main.clientWidth,sw:main.scrollWidth,h:main.clientHeight,sh:main.scrollHeight}:null,top:{x:top.x,r:top.right,b:top.bottom}};});
 check(m.dw<=m.w,'document no horizontal overflow');check(m.main.sw<=m.main.w+1,'main no horizontal overflow');check(m.main.h>0&&m.main.sh>=m.main.h,'main scroll dimensions');check(m.top.x>=0&&m.top.r<=m.w+1,'header bounds');}
async function tabs(page,expected){const items=page.getByRole('tab');check(JSON.stringify(await items.allTextContents())===JSON.stringify(expected),'exact role tab set');
 for(const title of expected){await page.getByRole('tab',{name:title,exact:true}).click();check(await page.getByRole('tab',{name:title,exact:true}).getAttribute('aria-selected')==='true','tab selectable '+title);check(await page.getByRole('tabpanel').count()===1,'only selected panel visible');}
 const first=items.first(),last=items.last();await first.focus();await page.keyboard.press('End');check(await last.getAttribute('aria-selected')==='true','End visible last tab');await page.keyboard.press('ArrowRight');check(await first.getAttribute('aria-selected')==='true','ArrowRight wraps');await page.keyboard.press('ArrowLeft');check(await last.getAttribute('aria-selected')==='true','ArrowLeft wraps');await page.keyboard.press('Home');check(await first.getAttribute('aria-selected')==='true','Home basic');}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:process.env.MEDICAL_BROWSER_EXE||'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}])for(const actor of roles){
  const x=await setup(browser,viewport,actor),p=x.page,manager=actor.role==='CASE_MANAGER';
  try{
   await x.go('case-detail.html?source=api&caseId='+x.id);await p.locator('#case-api-tab-2').waitFor();await p.waitForLoadState('networkidle');await header(x,actor);
   check(await p.locator('.parent-binding-panel').count()===(manager?1:0),'complete binding card role gate');
   check(await p.locator('#detail-panel-assignments').count()===(manager?1:0),'assignment panel role gate');
   await tabs(p,['基本資料','追蹤紀錄','表單紀錄',...(manager?['評估人員分配']:[])]);
   await p.getByRole('tab',{name:'追蹤紀錄',exact:true}).click();await p.locator('#detail-contact-timeline li').first().waitFor();check(await p.locator('#detail-contact-timeline li').count()>0,'existing tracking readable');
   await p.getByRole('tab',{name:'表單紀錄',exact:true}).click();await p.locator('.detail-form-record').first().waitFor();check(await p.getByRole('link',{name:/填答結果/}).count()>0,'submitted result link retained');await bounds(p);
   if(manager){
    await p.getByRole('tab',{name:'基本資料',exact:true}).click();const issue=p.locator('.parent-binding-actions button').first();await issue.waitFor();await p.waitForFunction(()=>!document.querySelector('.parent-binding-actions button').disabled);await issue.click();await p.getByText('A'.repeat(32),{exact:true}).waitFor();check(x.requests.filter(r=>r.p.endsWith('/invitations')).length===1,'manager invitation one POST');
    await p.getByRole('tab',{name:'評估人員分配',exact:true}).click();await p.locator('#assignment-add:enabled').waitFor();await p.locator('#assignment-add').click();await p.locator('#assignment-options-DOCTOR input').first().waitFor();await p.locator('#assignment-options-DOCTOR input').first().check();await p.locator('#assignment-save').click();await p.locator('#assignment-list li').first().waitFor();check(x.data().current.length===1,'manager assignment existing save');
    await p.getByRole('tab',{name:'評估人員分配',exact:true}).click();Object.assign(x.identity,roles[1]);const before=x.requests.length;await p.evaluate(()=>window.StaffAuth.requireStaffSession());await p.waitForFunction(()=>document.querySelectorAll('[role=tab]').length===3);check(await p.getByRole('tab',{name:'基本資料',exact:true}).getAttribute('aria-selected')==='true','inapp role change clamps old fourth tab');check(!x.requests.slice(before).some(r=>/parent-binding-status|invitation-eligibility|assessment-assignments/.test(r.p)),'role change no manager requests');
   }else{
    check(!x.requests.some(r=>/parent-binding-status|invitation-eligibility|\/invitations$|assessment-assignments/.test(r.p)),'staff no binding or assignment requests');
    await p.getByRole('tab',{name:'基本資料',exact:true}).click();check(await p.locator('#case-api-panel-0').evaluate(e=>e.lastElementChild.id==='detail-basic-sensitive-note'),'no empty binding placeholder');
   }
   await p.goto(base.origin+'/case-detail.html?source=api&caseId='+x.id+'&tab=forms');await p.locator('#case-api-tab-2[aria-selected=true]').waitFor();await p.reload();await p.locator('#case-api-tab-2[aria-selected=true]').waitFor();check(true,'forms deep link and refresh');
   await p.screenshot({path:path.join(process.env.TEMP,'medical-role-ui-'+actor.title+'-'+viewport.width+'.png'),fullPage:true});check(x.errors.length===0,'no console page errors '+x.errors);
  }finally{await p.setViewportSize({width:1280,height:720});await x.context.close();}
 }
 // All active shared-header pages, trusted classification fallbacks, and long names.
 for(const actor of [roles[0],roles[1],roles[2],{role:'MEDICAL_STAFF',professionalType:'UNKNOWN',displayName:null,title:'醫療人員'},{role:'MEDICAL_STAFF',displayName:'合成醫師名稱含醫師文字',title:'醫療人員'},{role:'CASE_MANAGER',professionalType:'DOCTOR',displayName:'合成長姓名'.repeat(18),title:'個案管理師'}]){
  const x=await setup(browser,{width:1440,height:900},actor);
  try{for(const page of ['staff-dashboard.html','cases.html','case-create.html','case-edit.html?caseId='+x.id,'case-detail.html?caseId='+x.id,'case-detail-empty.html?caseId='+x.id,'form-assign.html?caseId='+x.id,'response-detail.html?caseId='+x.id+'&taskId='+x.tasks[1].taskId]){
    await x.go(page+(page.includes('?')?'&':'?')+'source=api');await x.page.waitForLoadState('networkidle');await header(x,actor);await bounds(x.page);
   }
   const before=x.requests.length;await x.page.locator('#staff-user-toggle').click();await x.page.locator('#staff-header-logout').click();await x.page.waitForURL('**/staff-login.html?source=api');check(x.requests.slice(before).some(r=>r.p==='/api/auth/logout'&&r.method==='POST'),'existing logout used');check(x.errors.length===0,'shared headers no page errors '+x.errors);
  }finally{await x.page.setViewportSize({width:1280,height:720});await x.context.close();}
 }
 console.log(JSON.stringify({passed,viewports:['1440x900','390x844'],source:'isolated synthetic HTTP responses; no live backend'}));
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
