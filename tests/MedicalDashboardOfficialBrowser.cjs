'use strict';
// Dashboard-only isolated HTTPS browser fixture; never starts the API Host or accesses MySQL.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright');
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
const fixture=require('./MedicalDashboardFixture.cjs');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://dashboard-wiring.invalid';
let checks=0;const check=(v,label)=>{assert.ok(v,label);checks++;};
async function setup(browser,viewport,permissions=['case.dashboard.read']){
 const context=await browser.newContext({viewport}),page=await context.newPage(),calls=[],errors=[];
 let scenario='normal',release,delayed;
 page.on('pageerror',e=>errors.push(e.message));
 function snapshot(filter,cursor){const summary=fixture.summary(),reminders=fixture.reminders(filter);reminders.items.forEach((r,i)=>{r.title=['評估預約','後續待辦','待填問卷'][i%3];r.kind=['APPOINTMENT','FOLLOW_UP','QUESTIONNAIRE'][i%3];r.displayName=r.caseCode;});
  if(filter==='all'){reminders.totalCount=6;reminders.items=cursor?reminders.items.slice(3):reminders.items.slice(0,3);reminders.nextCursor=cursor?null:'opaque+/=';}
  if(scenario==='long')reminders.items.forEach((r,i)=>{r.caseCode='CASE-'+String(i)+'-正式識別碼'.repeat(30);r.displayName=i===0?'歐○'+ '○'.repeat(40)+'安':r.caseCode;r.assessmentDate=i===0?'2026-12-20':null;r.updatedAtUtc='2026-12-08T16:30:00Z';});
  if(scenario==='missing')delete reminders.items[0]?.updatedAtUtc;
  if(scenario==='empty')reminders.items=[],reminders.totalCount=0,reminders.nextCursor=null;
  if(scenario==='mismatch')reminders.snapshotId='wrong';
  if(scenario==='timestamp')reminders.generatedAtUtc='2026-12-07T01:00:00Z';
  return {summary,reminders};
 }
 await page.route('**/*',async route=>{
  const req=route.request(),url=new URL(req.url());if(url.origin!==origin)return route.abort();
  const json=(v,status=200)=>route.fulfill({status,contentType:'application/json',body:JSON.stringify(v)});
  if(url.pathname==='/api/auth/me')return json({userId:'30000000-0000-4000-8000-000000000001',username:'隔離驗收',role:scenario==='medical-role'?'MEDICAL_STAFF':'CASE_MANAGER',permissions});
  if(url.pathname==='/api/medical/dashboard'){
   const filter=url.searchParams.get('filter'),cursor=url.searchParams.get('cursor');calls.push({filter,cursor,url:req.url(),method:req.method()});
   assert.equal(url.searchParams.get('pageSize'),'20');assert.equal(req.method(),'GET');
   if(scenario==='delayed'&&filter==='pending-contact'){delayed=snapshot(filter,cursor);await new Promise(r=>release=r);return json(delayed);}
   if(scenario==='expire'&&cursor)return json({code:'CURSOR_EXPIRED'},409);
   if(scenario==='expire-twice'&&(cursor||calls.at(-2)?.cursor))return json({code:'CURSOR_EXPIRED'},409);
   if(['401','403','503'].includes(scenario))return json({code:'SYNTHETIC_FAILURE'},Number(scenario));
   return json(snapshot(filter,cursor));
  }
  if(url.pathname.startsWith('/api/'))return json({},503);
  try{const file=path.resolve(root,'.'+url.pathname);assert.ok(file.startsWith(root+path.sep));const body=await fs.readFile(file),contentType={'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream';return route.fulfill({body,contentType});}catch{return route.fulfill({status:404});}
 });
 const load=async()=>{await page.goto(origin+'/staff-dashboard.html?source=api');await page.waitForFunction(()=>window.StaffAuth?.getCurrentUser());};
 return {context,page,calls,errors,load,set:s=>scenario=s,release:()=>release?.()};
}
async function bounds(page){const size=await page.evaluate(()=>({w:innerWidth,h:innerHeight,scroll:document.documentElement.scrollWidth,main:document.querySelector('.dashboard-content').getBoundingClientRect().toJSON()}));check(size.scroll<=size.w,'document no horizontal overflow');check(size.main.width<=size.w,'main fits viewport');const b=await page.getByRole('button',{name:'下一頁',exact:true}).boundingBox();check(b.x>=0&&b.x+b.width<=size.w,'pagination horizontal bounds');}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:process.env.MEDICAL_BROWSER_EXE||'C:/Program Files/Google/Chrome/Application/chrome.exe'});
 try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844},{width:1024,height:768}]){
  const f=await setup(browser,viewport),{page,calls}=f;await f.load();await page.getByText('本頁 3 筆，共 6 筆提醒',{exact:true}).waitFor();
  check(await page.locator('[data-filter-case-status]').count()===4,'four filters');check((await page.locator('.dashboard-stat-value').allTextContents()).join(',')==='6,2,3,1','official six-state summary');
  check(await page.locator('#todo-list .todo-priority').count()===0,'no high priority');check(await page.locator('#todo-list [aria-label="優先程度：一般"]').count()===3,'normal neutral priority');
  check(!/DEMO-|王○安|林○樂/.test(await page.locator('.dashboard-content').innerText()),'no demo clinical rows');await bounds(page);
  check(await page.locator('.case-avatar svg').count()===3,'identifiers use neutral avatars');
  check((await page.locator('.case-person strong').allTextContents()).every(x=>x==='姓名未提供'),'caseCode never shown as name');
  check(await page.locator('[aria-label="期限未提供"]').count()===3,'no invented deadlines');
  check(await page.locator('.todo-filter-hint').innerText()==='依最近更新時間排列。','truthful sorting description');
  check(await page.locator('#staff-notification-count').isHidden(),'unknown notification count hidden');
  await page.locator('#staff-notification-toggle').click();
  const popup=await page.locator('#staff-notification-panel').boundingBox();check(popup.x>=0&&popup.y>=0&&popup.x+popup.width<=viewport.width&&popup.y+popup.height<=viewport.height,'notification dialog bounds');
  check(await page.locator('#staff-notification-empty').innerText()==='目前無可顯示的通知','unknown notifications not presented as zero pending');
  await page.keyboard.press('Escape');
  check(await page.locator('.staff-details small').textContent()==='個案管理師','session case manager role');
  const href=await page.locator('#todo-list .text-button').first().getAttribute('href');check(href==='case-detail.html?source=api&caseId='+fixture.reminders().items[0].caseId,'official detail link keeps exact caseId');
  const artifactDir=process.env.MEDICAL_DASHBOARD_ARTIFACT_DIR||process.env.TEMP||'.';await fs.mkdir(artifactDir,{recursive:true});
  await page.screenshot({path:path.join(artifactDir,'medical-dashboard-'+viewport.width+'.png'),fullPage:true});
  if(viewport.width===1440){const b=await page.getByRole('button',{name:'下一頁',exact:true}).boundingBox();check(b.y+b.height<=viewport.height,'desktop primary pagination visible');}
  await page.getByRole('button',{name:'下一頁',exact:true}).click();await page.waitForFunction(()=>Array.from(document.querySelectorAll('#todo-list .todo-case-status')).some(n=>n.textContent==='已完成'));check(calls.at(-1).cursor==='opaque+/=','cursor forwarded');check(await page.getByRole('button',{name:'下一頁',exact:true}).isDisabled(),'last page next disabled');
  for(const [filter,count] of [['pending-contact',2],['in-progress',3],['completed',1],['all',3]]){await page.locator(`[data-filter-case-status="${filter}"]`).click();await page.getByText(`本頁 ${count} 筆，共 ${filter==='all'?6:count} 筆提醒`,{exact:true}).waitFor();check(calls.at(-1).filter===filter&&calls.at(-1).cursor===null,'filter clears cursor');}
  f.set('expire');const start=calls.length;await page.getByRole('button',{name:'下一頁',exact:true}).click();await page.waitForFunction(()=>document.querySelector('#todo-list')?.children.length===3&&document.querySelector('.todo-empty').hidden);await page.waitForFunction(()=>!Array.from(document.querySelectorAll('button')).find(b=>b.textContent==='下一頁').disabled);check(calls.length===start+2&&calls.at(-1).cursor===null,'409 restarts first page once');
  f.set('expire-twice');const failedStart=calls.length;await page.getByRole('button',{name:'下一頁',exact:true}).click();await page.locator('.todo-empty').filter({hasText:'資料已變更'}).waitFor();check(calls.length===failedStart+2,'409 on recovery stops retry');check(await page.getByRole('button',{name:'下一頁',exact:true}).isDisabled(),'cursor cleared after failed recovery');
  f.set('normal');await page.getByRole('button',{name:'重新查詢',exact:true}).click();await page.getByText('本頁 3 筆，共 6 筆提醒',{exact:true}).waitFor();
  f.set('delayed');await page.locator('[data-filter-case-status="pending-contact"]').click();await page.waitForFunction(()=>document.querySelector('.todo-empty').textContent==='正在載入…');await page.locator('[data-filter-case-status="completed"]').click();await page.getByText('本頁 1 筆，共 1 筆提醒',{exact:true}).waitFor();f.release();await page.waitForLoadState('networkidle');check(await page.locator('#todo-list .todo-item').count()===1,'stale response discarded');check(await page.locator('[data-filter-case-status="completed"]').getAttribute('aria-pressed')==='true','latest filter selected');
  for(const state of ['mismatch','timestamp','empty']){f.set(state);await page.getByRole('button',{name:'重新查詢',exact:true}).click();await page.waitForFunction(()=>document.querySelector('.todo-empty').textContent!=='正在載入…');check(await page.locator('#todo-list .todo-item').count()===0,state+' no stale rows');if(state==='empty')check(await page.locator('.dashboard-stat-value').first().innerText()==='6','empty feed preserves official summary');else check(await page.locator('.dashboard-stat-value').first().innerText()==='未提供','mixed snapshot rejected');}
  f.set('long');await page.getByRole('button',{name:'重新查詢',exact:true}).click();await page.locator('.todo-assessment-date').waitFor();await bounds(page);
  check(await page.locator('.case-avatar').first().innerText()==='歐','surname avatar uses name');
  check(await page.locator('.todo-updated-at').first().innerText()==='2026/12/09','Taipei calendar date only');
  check(await page.locator('.todo-assessment-date').innerText()==='2026/12/20','assessment date formatted and not fabricated for other rows');
  await page.screenshot({path:path.join(process.env.MEDICAL_DASHBOARD_ARTIFACT_DIR||process.env.TEMP||'.','medical-dashboard-long-'+viewport.width+'.png'),fullPage:true});
  check(await page.locator('.todo-tracking-dates .todo-assessment').count()===1,'only supplied assessment shown');
  const identityBounds=await page.locator('.case-identity').first().boundingBox();const codeBounds=await page.locator('.todo-case-code').first().boundingBox();check(codeBounds.width<=identityBounds.width,'long unchanged code wraps within identity');
  f.set('missing');await page.getByRole('button',{name:'重新查詢',exact:true}).click();await page.locator('.todo-empty').filter({hasText:'無法載入'}).waitFor();check(await page.locator('#todo-list .todo-item').count()===0,'missing required field fails closed');
  f.set('medical-role');await f.load();await page.getByText('本頁 3 筆，共 6 筆提醒',{exact:true}).waitFor();check(await page.locator('.staff-details small').textContent()==='醫療人員','session medical staff role');
  if(viewport.width===1440){await page.locator('#todo-list .text-button').first().click();await page.waitForURL('**/case-detail.html?source=api&caseId=*');check(new URL(page.url()).searchParams.get('caseId')===fixture.reminders().items[0].caseId,'detail navigation exact UUID');}
  check(f.errors.length===0,'no page errors '+f.errors);await page.setViewportSize({width:1280,height:720});await f.context.close();
 }
 const denied=await setup(browser,{width:1440,height:900},[]);await denied.load();await denied.page.getByText('您沒有查閱儀表板的權限。',{exact:true}).waitFor();check(denied.calls.length===0,'no permission no dashboard HTTP');await denied.context.close();
 for(const status of ['401','403','503']){const f=await setup(browser,{width:1440,height:900});f.set(status);await f.page.goto(origin+'/staff-dashboard.html?source=api');if(status==='401')await f.page.waitForURL('**/staff-login.html?source=api');else await f.page.locator('.todo-empty').filter({hasText:status==='403'?'您沒有查閱':'無法載入'}).waitFor();check(f.calls.length===1,'HTTP '+status+' no retry or fallback');check(await f.page.locator('#todo-list .todo-item').count()===0,'HTTP '+status+' no fixture rows');await f.context.close();}
 console.log(JSON.stringify({passed:checks,viewports:['1440x900','390x844','1024x768'],database:'none'}));
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
