"use strict";
// Synthetic routes only; gates are explicitly released, no timer-based race simulation.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),fixture=require('./MedicalBasicTabFixture.cjs');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://sensitive-tabs.invalid',ids=['detail-national-id','detail-address','detail-phone','detail-email'],masks=['A*******89','新北市********','0912******','s***@example.invalid'];let passed=0;
const check=(x,label)=>{assert.ok(x,label);passed++;};
async function setup(browser,viewport,actor={role:'CASE_MANAGER'}){
 const context=await browser.newContext({viewport}),page=await context.newPage(),f=fixture.create(),pending=[],errors=[];let delayed=false,reads=0;f.permissions.push('case.sensitive.read');page.setDefaultTimeout(6000);page.on('pageerror',()=>errors.push(1));
 const raw=structuredClone(f.record),ordinary={...raw,nationalId:masks[0],address:masks[1],primaryContact:{...raw.primaryContact,phone:masks[2],email:masks[3]}};
 await page.route('**/*',async route=>{const req=route.request(),u=new URL(req.url());if(u.origin!==origin)return route.abort();const send=(body,status=200)=>route.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
 if(u.pathname.startsWith('/api/')){
  check(req.method()==='GET','no writes');
  if(u.pathname==='/api/auth/me')return send({...f.respond(u.pathname).body,...actor,permissions:f.permissions});
  if(u.pathname.endsWith('/invitation-eligibility'))return send({canIssue:false,reason:'ALREADY_BOUND',activeInvitationExpiresAtUtc:null});
  if(u.pathname.endsWith('/sensitive')){reads++;if(!delayed)return send(raw);let release;const gate=new Promise(r=>release=r);pending.push({release});const result=await gate;return send(result.body??raw,result.status??200);}
  if(u.pathname==='/api/cases/'+raw.caseId)return send(ordinary);const r=f.respond(u.pathname,req.method());return send(r.body,r.status);
 }
 try{const file=path.resolve(root,'.'+u.pathname);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}
 });
 await page.goto(origin+'/case-detail.html?source=api&caseId='+raw.caseId);await page.locator('#detail-national-id').waitFor();await page.waitForLoadState('networkidle');
 const toggle=id=>page.locator('#'+id).locator('..').locator('button'),tab=name=>page.getByRole('tab',{name,exact:true});
 const verify=async()=>{for(const [i,id]of ids.entries()){check(await page.locator('#'+id).textContent()===masks[i],'original mask restored in DOM');check(await toggle(id).getAttribute('aria-pressed')==='false','eye reset');}const html=await page.locator('html').evaluate(e=>e.outerHTML);for(const value of [raw.nationalId,raw.address,raw.primaryContact.phone,raw.primaryContact.email])check(!html.includes(value),'raw value absent from full DOM and attributes');};
 const reveal=async id=>{await toggle(id).click();await page.waitForFunction(id=>document.getElementById(id).parentElement.querySelector('button').getAttribute('aria-pressed')==='true',id);};
 const release=async(index,result={})=>{const response=page.waitForResponse(r=>r.url().endsWith('/sensitive'));pending[index].release(result);await (await response).finished();await page.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r))));};
 return {context,page,pending,raw,errors,toggle,tab,verify,reveal,release,reads:()=>reads,delay:()=>delayed=true};
}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}]){
  const x=await setup(browser,viewport),p=x.page;await x.verify();check(x.reads()===0,'no automatic disclosure');
  for(const target of ['追蹤紀錄','評估人員分配','表單紀錄']){
   for(const id of ids){await x.reveal(id);const count=x.reads();await x.tab(target).click();await x.verify();check(await x.tab(target).getAttribute('aria-selected')==='true','target tab usable');await x.tab('基本資料').click();await x.verify();check(x.reads()===count,'return does not disclose automatically');await x.reveal(id);check(x.reads()===count+1,'return requires fresh audited request');await x.toggle(id).click();}
   for(const id of ids)await x.reveal(id);await x.tab(target).click();await x.verify();await x.tab('基本資料').click();await x.verify();
  }
  await x.reveal(ids[0]);await x.tab('基本資料').focus();await p.keyboard.press('ArrowRight');await x.verify();await x.tab('基本資料').click();
  await x.reveal(ids[1]);await p.evaluate(()=>{Object.defineProperty(document,'hidden',{configurable:true,get:()=>true});document.dispatchEvent(new Event('visibilitychange'));});await x.verify();
  check(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'document width');check(await p.locator('main').evaluate(e=>e.scrollWidth<=e.clientWidth+1),'main width');check(x.errors.length===0,'no browser errors');await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const actor of [{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}]){const x=await setup(browser,{width:1440,height:900},actor);for(const target of ['追蹤紀錄','表單紀錄','基本資料'])await x.tab(target).click();await x.verify();check(await x.page.locator('.detail-sensitive-toggle:disabled').count()===4,'clinical roles still denied');check(x.reads()===0,'no clinical sensitive request');await x.context.close();}
 for(const oldStatus of [200,403,503]){
  const x=await setup(browser,{width:1440,height:900}),p=x.page;x.delay();await x.toggle(ids[1]).click();await p.waitForFunction(()=>document.querySelector('#detail-address').textContent==='查詢中…');while(x.pending.length<1)await new Promise(setImmediate);
  await x.tab('追蹤紀錄').click();await x.verify();await x.tab('基本資料').click();await x.verify();await x.toggle(ids[1]).click();while(x.pending.length<2)await new Promise(setImmediate);
  await x.release(0,{status:oldStatus});check(await x.toggle(ids[1]).isDisabled(),'old finalizer cannot enable new request');check(await p.locator('#detail-address').innerText()==='查詢中…','old success/error cannot paint new request');
  await x.release(1);check(await x.toggle(ids[1]).getAttribute('aria-pressed')==='true','new request alone discloses');await x.toggle(ids[1]).click();await x.verify();await x.context.close();
 }
 for(const oldStatus of [200,503]){
  const x=await setup(browser,{width:1440,height:900}),p=x.page;x.delay();await x.toggle(ids[0]).click();while(x.pending.length<1)await new Promise(setImmediate);await x.tab('表單紀錄').click();await x.tab('基本資料').click();await x.toggle(ids[0]).click();while(x.pending.length<2)await new Promise(setImmediate);
  await x.release(1);const fresh=await p.locator('#'+ids[0]).innerText();await x.release(0,{status:oldStatus,body:{...x.raw,nationalId:'synthetic-stale-value'}});check(await p.locator('#'+ids[0]).innerText()===fresh,'late old response cannot overwrite new disclosure');check(await x.toggle(ids[0]).getAttribute('aria-pressed')==='true','late old failure cannot reset new eye');await x.toggle(ids[0]).click();await x.verify();await x.context.close();
 }
 const x=await setup(browser,{width:1440,height:900});x.delay();await x.toggle(ids[2]).click();while(x.pending.length<1)await new Promise(setImmediate);await x.tab('評估人員分配').click();await x.release(0);await x.verify();await x.context.close();
 console.log(JSON.stringify({passed,source:'isolated synthetic with controlled deferred responses',sharedWrites:0}));}finally{await browser.close();}})().catch(e=>{console.error('Sensitive tab acceptance failed ('+e.name+'); raw values suppressed.');console.error(e.stack.split('\n').filter(l=>/^\s+at /.test(l)).join('\n'));process.exitCode=1;});
