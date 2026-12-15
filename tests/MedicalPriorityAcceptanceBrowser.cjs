"use strict";
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),base=require('./MedicalFinalWiringFixture.cjs'),tracking=require('./MedicalTrackingFixture.cjs'),dashboard=require('./MedicalDashboardFixture.cjs');
let passed=0;const check=(v,label)=>{assert.ok(v,label);passed++;};
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}])for(const actor of [{role:'CASE_MANAGER'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}]){
  const x=await base.setup(browser,viewport,[...base.all,'case.dashboard.read']),f=tracking.create();
  await x.page.route('**/api/**',r=>{const req=r.request(),u=new URL(req.url()),p=u.pathname;check(req.method()==='GET','read-only role layout');const send=(body,status=200)=>r.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
   if(p==='/api/auth/me')return send({userId:'30000000-0000-4000-8000-000000000001',username:'synthetic',displayName:'隔離人員',...actor,permissions:[...f.permissions,'case.dashboard.read']});
   if(p==='/api/medical/dashboard')return send({summary:dashboard.summary(),reminders:dashboard.reminders(u.searchParams.get('filter')||'all')});
   if(p==='/api/cases/search')return send({items:[f.record],totalCount:1,page:1,pageSize:10});
   if(p.endsWith('/invitation-eligibility'))return send({canIssue:false,reason:'ALREADY_BOUND',activeInvitationExpiresAtUtc:null});
   if(p.endsWith('/appointments/current'))return send({appointment:null});
   const v=f.respond(p,req.method(),null,u.searchParams);return send(v.body,v.status);
  });
  for(const entry of ['staff-dashboard.html','cases.html','case-detail.html','case-edit.html','case-create.html']){
   await x.go(entry+'?source=api&caseId='+f.record.caseId);await x.page.waitForLoadState('networkidle');
   check(await x.page.locator('[data-case-priority-ui]:visible').count()===0,'case priority hidden '+entry);
   check(await x.page.locator('#staff-notification-toggle:visible').count()===0,'notification remains hidden');
   check(await x.page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'document width '+entry);
   check(await x.page.locator('main').evaluate(e=>e.scrollWidth<=e.clientWidth+1&&e.scrollHeight>=e.clientHeight),'main scroll '+entry);
   if(entry==='staff-dashboard.html'){check(await x.page.locator('.todo-item').count()>0,'formal reminders retained');check(await x.page.locator('.todo-normal-priority:visible').count()===0,'dashboard priority removed');}
   if(entry==='cases.html')check(!(await x.page.locator('#cases-sort').innerText()).includes('優先'),'priority sort entry removed');
   if(entry==='case-detail.html'){check(await x.page.locator('.detail-summary-card:visible').count()===2,'two balanced upper cards');await x.page.getByRole('tab',{name:'追蹤紀錄',exact:true}).click();check(await x.page.locator('#caseTodoPriority').count()===1,'follow-up priority retained');check(await x.page.locator('#caseTodoPriority option').count()>=2,'follow-up choices retained');}
   if(entry==='case-edit.html')check(await x.page.locator('#priority').count()===1,'original code retained');
   check(x.errors.length===0,'no page errors');
  }
  await x.page.setViewportSize({width:1280,height:720});await x.context.close();
 }
 console.log(JSON.stringify({passed,source:'isolated synthetic',roles:3,viewports:['1440x900','390x844'],sharedWrites:0}));
 }finally{await browser.close();}})().catch(e=>{console.error(e.name+': '+e.message.split('\n')[0]);process.exitCode=1;});
