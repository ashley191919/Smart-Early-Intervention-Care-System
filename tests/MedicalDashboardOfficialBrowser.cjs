'use strict';
// Actual Dashboard assets with isolated scoped API responses; no real login, service, or MySQL.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright');
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
const fixture=require('./MedicalDashboardFixture.cjs'),caseRecord=require('./MedicalCaseFixtures.cjs').records[0];
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://dashboard-pagination.invalid';
const actors=[{role:'CASE_MANAGER',displayName:'合成個管師'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR',displayName:'合成醫師'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST',displayName:'合成治療師'}];
let passed=0;const check=(value,label)=>{assert.ok(value,label);passed++;};
async function setup(browser,viewport,actor,count){
 const context=await browser.newContext({viewport}),page=await context.newPage(),calls=[],errors=[];let generation=0,expire=false,failure=0,release=null,delayFilter=null;
 page.on('pageerror',e=>errors.push(e.message));
 const snapshots=new Map(),rows=Array.from({length:count},(_,i)=>({...fixture.reminders().items[i%6],reminderId:'synthetic-reminder-'+String(i+1).padStart(3,'0'),title:'合成追蹤提醒 '+(i+1),displayName:'合○兒'}));
 await page.route('**/*',async route=>{
  const req=route.request(),url=new URL(req.url()),p=url.pathname;if(url.origin!==origin)return route.abort();
  const json=(v,status=200)=>route.fulfill({status,contentType:'application/json',body:JSON.stringify(v)});
  if(p==='/api/auth/me')return json({userId:'30000000-0000-4000-8000-000000000001',username:'opaque',permissions:['case.dashboard.read','case.read'],...actor});
  if(p==='/api/cases/search')return json({items:[caseRecord],page:1,pageSize:10,totalCount:1});
  if(p==='/api/medical/dashboard'){
   const q=Object.fromEntries(url.searchParams);calls.push(q);check(req.method()==='GET'&&q.pageSize==='10'&&!('cursor'in q),'numbered scoped GET, ten items, no cursor');check(Object.keys(q).every(k=>['filter','page','pageSize','snapshot'].includes(k)),'no actor or scope override');
   if(failure)return json({code:'UNAVAILABLE'},failure);
   if(expire&&q.snapshot){expire=false;return json({code:'CURSOR_EXPIRED'},409);}
   const filter=q.filter,pageNo=+q.page;let token=q.snapshot;if(!token){token='opaque+/='+filter+'-'+(++generation);snapshots.set(token,{filter,snapshotId:'snapshot-'+generation});}
   const snapshot=snapshots.get(token);if(!snapshot||snapshot.filter!==filter)return json({},400);
   const filtered=rows.filter(r=>filter==='all'||require('../EarlyInterventionCare.Api/wwwroot/js/medical-dashboard-data.js').category(r.caseStatus)===filter),summary={...fixture.summary(),snapshotId:snapshot.snapshotId};
   const response={summary,reminders:{snapshotId:summary.snapshotId,generatedAtUtc:summary.generatedAtUtc,filter,totalCount:filtered.length,items:filtered.slice((pageNo-1)*10,pageNo*10),nextCursor:null,page:pageNo,pageSize:10,totalPages:Math.ceil(filtered.length/10),snapshotToken:token}};
   if(filter===delayFilter){delayFilter=null;await new Promise(r=>release=r);}
   return json(response);
  }
  if(p.startsWith('/api/'))return json({},404);
  try{const file=path.resolve(root,'.'+p);assert.ok(file.startsWith(root+path.sep));return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}
 });
 return {context,page,calls,errors,rows,expire:()=>expire=true,fail:n=>failure=n,delay:f=>delayFilter=f,release:()=>release?.(),open:()=>page.goto(origin+'/staff-dashboard.html?source=api')};
}
const selected=page=>page.locator('.cases-pagination [aria-current="page"]');
async function ready(page,count,current=1){await page.locator('.todo-result-count').filter({hasText:new RegExp('^共 '+count+' 筆$')}).waitFor();await page.waitForFunction(n=>document.querySelector('.cases-pagination [aria-current=page]')?.textContent===String(n)&&document.querySelector('.todo-panel').getAttribute('aria-busy')==='false',current);}
async function style(page,selector){return page.locator(selector).evaluate(e=>{const s=getComputedStyle(e);return Object.fromEntries(['display','minWidth','height','padding','fontFamily','fontSize','color','backgroundColor','border','borderRadius','gap','marginTop','paddingTop','borderTop'].map(k=>[k,s[k]]));});}
async function bounds(page){const v=page.viewportSize();await page.locator('.cases-list-footer').scrollIntoViewIfNeeded();const state=await page.evaluate(()=>{const main=document.querySelector('main');return {w:innerWidth,h:innerHeight,dw:document.documentElement.scrollWidth,dh:document.documentElement.scrollHeight,mainWidth:main.clientWidth,mainScrollWidth:main.scrollWidth,mainHeight:main.clientHeight,mainScrollHeight:main.scrollHeight};});check(state.dw<=v.width&&state.mainScrollWidth<=state.mainWidth+1,'document and main no horizontal overflow');check(state.mainHeight>0&&state.mainScrollHeight>=state.mainHeight,'main scroll dimensions');
 for(const selector of ['.cases-list-footer','.cases-pagination','.todo-result-count']){const b=await page.locator(selector).boundingBox();check(b.x>=0&&b.x+b.width<=v.width+1&&b.y>=0&&b.y+b.height<=v.height+1,'footer visible bounds '+selector);}
 const count=await page.locator('.todo-result-count').boundingBox(),nav=await page.locator('.cases-pagination').boundingBox();check(count.x<nav.x&&Math.abs((count.y+count.height/2)-(nav.y+nav.height/2))<3,'left total and right pages aligned');
}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:process.env.MEDICAL_BROWSER_EXE||'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}]){
  const reference=await setup(browser,viewport,actors[0],0);await reference.page.goto(origin+'/cases.html?source=api');await reference.page.locator('#cases-pagination [aria-current=page]').waitFor();
  const referenceButton=await style(reference.page,'.cases-page-button.is-current'),referenceOther=await style(reference.page,'.cases-page-button:first-child'),referenceFooter=await style(reference.page,'.cases-list-footer');await reference.context.close();
  for(const actor of actors)for(const count of [0,1,10,11,22]){
   const x=await setup(browser,viewport,actor,count),p=x.page;try{
    await x.open();await ready(p,count);check(await p.locator('#todo-list .todo-item').count()===Math.min(count,10),'page one uses actual API items');check(await p.locator('.cases-pagination button').allTextContents().then(a=>a.join(' '))===(count>10?(count>20?'‹ 1 2 3 ›':'‹ 1 2 ›'):'‹ 1 ›'),'complete numbered row even zero or one page');
    check(await p.getByRole('button',{name:'上一頁',exact:true}).isDisabled(),'first previous disabled');check(await p.getByRole('button',{name:'下一頁',exact:true}).isDisabled()===(count<=10),'last next disabled');
    assert.deepEqual(await style(p,'.cases-page-button.is-current'),referenceButton);passed++;assert.deepEqual(await style(p,'.cases-page-button:first-child'),referenceOther);passed++;assert.deepEqual(await style(p,'.cases-list-footer'),referenceFooter);passed++;
    check(await p.locator('.todo-panel').getByRole('button').allTextContents().then(t=>!t.includes('重新查詢')),'no extra pagination action');
    await bounds(p);
    if(count>10){const first=x.calls[0];await p.getByRole('button',{name:'下一頁',exact:true}).click();await ready(p,count,2);check(x.calls.at(-1).page==='2'&&x.calls.at(-1).snapshot,'next requests backend page');const token=x.calls.at(-1).snapshot;check(!first.snapshot,'first request fresh snapshot');
     if(count===22){await p.getByRole('button',{name:'第 3 頁',exact:true}).click();await ready(p,count,3);check(await p.locator('#todo-list .todo-item').count()===2,'last page two rows');check(x.calls.at(-1).snapshot===token&&x.calls.at(-1).page==='3','numbered jump keeps snapshot');check(await p.getByRole('button',{name:'下一頁',exact:true}).isDisabled(),'last page next disabled');await p.getByRole('button',{name:'上一頁',exact:true}).click();await ready(p,count,2);}
     await p.getByRole('button',{name:'第 1 頁',exact:true}).click();await ready(p,count);check(x.calls.at(-1).snapshot===token,'back to page one keeps snapshot');
     await p.getByRole('button',{name:'第 2 頁',exact:true}).click();await ready(p,count,2);await p.locator('[data-filter-case-status="completed"]').click();const filtered=x.rows.filter(r=>r.caseStatus==='COMPLETED').length;await ready(p,filtered);check(x.calls.at(-1).page==='1'&&!x.calls.at(-1).snapshot,'filter resets numbered page and snapshot');
     await p.locator('[data-filter-case-status="all"]').click();await ready(p,count);x.expire();const before=x.calls.length;await p.getByRole('button',{name:'第 2 頁',exact:true}).click();await ready(p,count);check(x.calls.length===before+2&&!x.calls.at(-1).snapshot,'expired snapshot restarts once');
    }
    if(count===22){await p.locator('.cases-list-footer').scrollIntoViewIfNeeded();await p.screenshot({path:path.join(process.env.TEMP,'medical-dashboard-footer-'+(actor.professionalType||actor.role)+'-'+viewport.width+'.png')});}
    check(x.errors.length===0,'no page console errors '+x.errors);
   }finally{await p.setViewportSize({width:1280,height:720});await x.context.close();}
  }
 }
 // A delayed old filter cannot restore its footer or data after a newer filter.
 const stale=await setup(browser,{width:1440,height:900},actors[0],22);await stale.open();await ready(stale.page,22);stale.delay('pending-contact');await stale.page.locator('[data-filter-case-status="pending-contact"]').click();await stale.page.locator('[data-filter-case-status="completed"]').click();await ready(stale.page,3);stale.release();await stale.page.waitForLoadState('networkidle');check(await stale.page.locator('.todo-result-count').textContent()==='共 3 筆','stale filter cannot overwrite count');await stale.context.close();
 console.log(JSON.stringify({passed,viewports:['1440x900','390x844'],scenarios:[0,1,10,11,22],database:'none'}));
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
