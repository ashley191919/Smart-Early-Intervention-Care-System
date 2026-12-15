"use strict";
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),base=require('./MedicalFinalWiringFixture.cjs'),tracking=require('./MedicalTrackingFixture.cjs');let passed=0;const check=(v,label)=>{assert.ok(v,label);passed++;};
async function setup(browser,mode='normal',actor={role:'CASE_MANAGER'},viewport={width:1440,height:900}){
 const x=await base.setup(browser,viewport),f=tracking.create({long:true}),calls=[],waiting=[];let summaryFailure=false;
 f.contacts[0].contactDate='2026-12-14';f.contacts.slice(1).forEach(r=>{r.contactDate='2026-12-01';r.contactResult='NO_ANSWER';});
 if(mode==='empty'){f.contacts.splice(0);f.appointments.splice(0);}
 const permissions=f.permissions.filter(p=>mode!=='denied'||!['case.contact_record.read','case.appointment.read'].includes(p));
 await x.page.route('**/api/**',async r=>{const req=r.request(),u=new URL(req.url()),p=u.pathname,m=req.method();calls.push({p,m,q:Object.fromEntries(u.searchParams)});const json=(body,status=200)=>r.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
  if(p==='/api/auth/me')return json({userId:'30000000-0000-4000-8000-000000000001',username:'synthetic',...actor,permissions});
  const summary=p.endsWith('/appointments/current')||p.endsWith('/contact-records')&&u.searchParams.get('pageSize')==='1';
  if(summary&&mode==='delay')await new Promise(resolve=>waiting.push(resolve));
  if(summary&&(mode==='failure'||summaryFailure))return json({code:'SYNTHETIC_READ_FAILURE'},404);
  if(p.endsWith('/contact-records')&&m==='GET'){const rows=[...f.contacts].sort((a,b)=>(b.contactDate+b.contactTime).localeCompare(a.contactDate+a.contactTime)||b.contactRecordId.localeCompare(a.contactRecordId));const n=+(u.searchParams.get('page')||1),size=+(u.searchParams.get('pageSize')||20);return json(rows.slice((n-1)*size,n*size));}
  const v=f.respond(p,m,req.postDataJSON(),u.searchParams);return json(v.body,v.status);
 });
 await x.go('case-detail.html?source=api&caseId='+f.record.caseId);await x.page.getByRole('tab',{name:'追蹤紀錄',exact:true}).click();if(mode!=='delay')await x.page.waitForLoadState('networkidle');
 return {...x,f,calls,release:()=>waiting.splice(0).forEach(fn=>fn()),failSummary:()=>summaryFailure=true};
}
const contact=p=>p.locator('#detail-contact-summary dd'),appointment=p=>p.locator('[data-tracking-appointment-progress]');
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const actor of [{role:'CASE_MANAGER'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}])for(const viewport of [{width:1440,height:900},{width:390,height:844}]){
  const x=await setup(browser,'normal',actor,viewport),p=x.page;check(await contact(p).innerText()==='已聯絡','latest contact result');check(await appointment(p).innerText()==='已預約','shared current appointment');check(x.calls.some(c=>c.p.endsWith('/contact-records')&&c.q.page==='1'&&c.q.pageSize==='1'),'fixed server first row');
  await p.getByRole('button',{name:'下一頁聯絡紀錄',exact:true}).click();await p.waitForFunction(()=>document.querySelector('#detail-contact-timeline').children.length===2);check(await contact(p).innerText()==='已聯絡','page two never replaces summary');check((await p.locator('.detail-tracking-summary dd').nth(2).innerText())==='1 / 2 已完成','form completion retained');check((await p.locator('#appointment-history-list').innerText()).includes('修改預約'),'history retained');check(x.errors.length===0,'no page errors');await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const [mode,c,a]of [['empty','待聯絡','目前無有效預約'],['failure','查詢失敗，請重試','查詢失敗，請重試'],['denied','無查閱權限','無查閱權限']]){const x=await setup(browser,mode);check(await contact(x.page).innerText()===c&&await appointment(x.page).innerText()===a,'distinct '+mode);await x.context.close();}
 const late=await setup(browser,'delay');check(await contact(late.page).innerText()==='載入中…'&&await appointment(late.page).innerText()==='載入中…','loading distinct');await late.page.evaluate(()=>document.dispatchEvent(new Event('medical-case-context-changed')));late.release();await late.page.waitForLoadState('networkidle');check(await contact(late.page).innerText()==='未提供'&&await appointment(late.page).innerText()==='未提供','stale scope response discarded');await late.context.close();
 const x=await setup(browser,'empty'),p=x.page;
 await p.locator('#add-contact-record').click();for(const [id,v]of Object.entries({contactDate:'2026-12-15',contactTime:'10:00',contactNote:'隔離聯絡記錄'}))await p.locator('#'+id).fill(v);for(const [id,v]of Object.entries({contactMethod:'phone',contactTarget:'primary-contact',contactResult:'needs-follow-up'}))await p.locator('#'+id).selectOption(v);await p.locator('#contact-form [type=submit]').click();await contact(p).filter({hasText:'需再次聯絡'}).waitFor();check(x.f.contacts.length===1,'confirmed contact refresh');
 await p.locator('#add-appointment').click();await p.locator('#assessmentDate').fill('2099-12-18');await p.locator('#assessmentTime').fill('09:30');await p.locator('#assessmentType').selectOption('initial');await p.locator('#appointment-save').click();await appointment(p).filter({hasText:'已預約'}).waitFor();check(x.f.appointments.length===1,'confirmed create refresh');
 const before=x.calls.filter(c=>c.p.endsWith('/appointments/current')).length;await p.locator('#edit-appointment').click();await p.locator('#assessmentType').selectOption('follow-up');await p.locator('#appointment-save').click();await p.locator('#appointment-modal').waitFor({state:'hidden'});await p.waitForLoadState('networkidle');check(x.calls.filter(c=>c.p.endsWith('/appointments/current')).length>before,'confirmed edit re-queries');
 await p.locator('#cancel-appointment').click();await p.locator('#appointment-cancel-confirm').click();await appointment(p).filter({hasText:'目前無有效預約'}).waitFor();check(await p.locator('#appointment-history-list li').count()===3,'create update cancel history preserved');check(x.errors.length===0,'mutations no errors');await x.context.close();
 console.log(JSON.stringify({passed,source:'isolated synthetic',roles:3,sharedWrites:0}));
 }finally{await browser.close();}})().catch(e=>{console.error(e.name+': '+e.message.split('\n')[0]);console.error(e.stack.split('\n').filter(l=>/^\s+at /.test(l)).join('\n'));process.exitCode=1;});
