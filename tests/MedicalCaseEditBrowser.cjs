'use strict';
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),fixture=require('./MedicalCaseEditFixture.cjs');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://case-edit.invalid',out=process.env.MEDICAL_EDIT_ARTIFACT_DIR||process.env.TEMP;
let passed=0;const check=(value,label)=>{assert.ok(value,label);passed++;};
async function setup(browser,options={},viewport={width:1440,height:900}){
 const context=await browser.newContext({viewport,timezoneId:options.timezone||'Asia/Taipei'}),page=await context.newPage(),f=fixture.create(options),errors=[];
 page.on('pageerror',e=>errors.push(e.message));
 await page.route('**/*',async route=>{const req=route.request(),url=new URL(req.url());if(url.origin!==origin)return route.abort();
  if(url.pathname.startsWith('/api/')){const r=f.respond(url.pathname,req.method(),req.postDataJSON(),url.searchParams);if(req.method()==='PUT'||req.method()==='PATCH')check(req.headers()['x-earlycare-csrf']==='synthetic-edit-csrf','existing CSRF transport');return route.fulfill({status:r.status,contentType:'application/json',body:JSON.stringify(r.body)});}
  try{const file=path.resolve(root,'.'+url.pathname);assert.ok(file.startsWith(root+path.sep));return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.png':'image/png','.svg':'image/svg+xml'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}
 });
 await page.goto(origin+'/case-edit.html?source=api&caseId='+f.record.caseId);await page.waitForLoadState('networkidle');
 return {context,page,f,errors};
}
const ready=page=>page.locator('#childName:enabled').waitFor();
const statusReady=page=>page.locator('#status:enabled').waitFor();
async function patch(page,target='TO_CONTACT'){await statusReady(page);await page.locator('#status').selectOption(target);await page.locator('#case-status-reason').fill('已確認聯繫安排');await page.locator('#case-status-save').click();}
async function bounds(page){check(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'document no horizontal overflow');const content=await page.locator('main').evaluate(e=>({w:e.clientWidth,sw:e.scrollWidth,h:e.clientHeight,sh:e.scrollHeight}));check(content.sw<=content.w,'content no horizontal overflow');await page.locator('#edit-case-submit').scrollIntoViewIfNeeded();const b=await page.locator('#edit-case-submit').boundingBox();check(b.x>=0&&b.y>=0&&b.x+b.width<=(await page.viewportSize()).width&&b.y+b.height<=(await page.viewportSize()).height,'save reachable in viewport');return content;}
(async()=>{await fs.mkdir(out,{recursive:true});const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:1024,height:768},{width:390,height:844}]){
  const x=await setup(browser,{},viewport),{page,f}=x;await ready(page);await statusReady(page);
  check((await page.locator('.create-section h2').allTextContents()).join(',')==='兒童基本資料,主要聯絡人資料,個案管理資訊','original card order');
  for(const [id,value] of Object.entries({childName:f.record.childName,birthDate:'2020-05-12',contactName:'王○美',phone:'0912***000',email:'s***@example.invalid'}))check(await page.locator('#'+id).inputValue()===value,'API maps '+id);
  check(await page.locator('#relationship option:checked').innerText()==='母親','relationship');
  for(const id of ['nationalId','contactName','relationship','phone','email','priority'])check(await page.locator('#'+id).isDisabled(),'read only '+id);
  const html=await page.locator('html').evaluate(e=>e.outerHTML);for(const value of [f.record.primaryContact.phone,f.record.primaryContact.email])check(!html.includes(value),'unmasked contact absent');
  check(await page.locator('#priority').inputValue()==='','no invented priority');
  const size=await bounds(page);if(viewport.width===1440){
   await page.locator('main').evaluate(e=>e.scrollTop=0);await page.screenshot({path:path.join(out,'case-edit-1440-top.png')});await page.locator('#edit-case-submit').scrollIntoViewIfNeeded();await page.screenshot({path:path.join(out,'case-edit-1440-bottom.png')});
   // Export the entire scrollable content at the same 1440 CSS px width; restore immediately.
   await page.addStyleTag({content:'html,body,.dashboard-shell,.page-area {height:auto!important;overflow:visible!important} main.dashboard-content {flex:none!important;height:auto!important;overflow:visible!important}'}).then(async style=>{await page.screenshot({path:path.join(out,'case-edit-1440-full.png'),fullPage:true});await style.evaluate(e=>e.remove());});
   check(size.sh>size.h,'desktop long form scrolls in content');
  }
  await page.locator('#childName').fill('定向更新姓名');await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:'變更已由服務確認'}).waitFor();
  const put=f.calls.find(c=>c.method==='PUT');check(Object.keys(put.body).sort().join(',')==='address,birthDate,childName,revision,sex','PUT exact allowlist');check(f.record.primaryContact.phone==='0912000000','contact unchanged');check(f.calls.filter(c=>c.method==='PATCH').length===0,'basic save never PATCHes');
  await page.getByRole('button',{name:'重新載入個案',exact:true}).click();await ready(page);await page.locator('#childName').fill('狀態更新前未存姓名');await patch(page);await page.locator('#case-status-feedback').filter({hasText:'已保存，並已重新載入'}).waitFor();
  check(await page.locator('#childName').inputValue()==='狀態更新前未存姓名','status save retains unsaved basic input');check(await page.locator('#edit-case-submit').isDisabled(),'status save requires basic requery');check(f.history[0].reason==='已確認聯繫安排','reason preserved');check(Object.keys(f.calls.find(c=>c.method==='PATCH').body).sort().join(',')==='newStatus,reason','PATCH exact contract');
  check(await page.locator('#edit-cancel-link').getAttribute('href')===await page.locator('#edit-back-link').getAttribute('href'),'cancel and back detail routes');
  if(viewport.width===1440)for(let i=2;i<=12;i++)f.history.push({...f.history[0],historyId:'50000000-0000-4000-8000-'+String(i).padStart(12,'0')});
  await page.locator('#edit-cancel-link').click();await page.waitForLoadState('networkidle');await page.getByRole('tab',{name:'追蹤紀錄',exact:true}).click();
  const history=page.getByRole('region',{name:'個案狀態管理'});check(await history.locator('li').count()===(viewport.width===1440?10:1),'tracking retains status history');
  if(viewport.width===1440){await history.getByRole('button',{name:'下一頁',exact:true}).click();await page.waitForFunction(()=>document.querySelector('[aria-label="個案狀態管理"] ol').children.length===2);check(await history.locator('li').count()===2,'history second page retained');await history.getByRole('button',{name:'上一頁',exact:true}).click();await page.waitForFunction(()=>document.querySelector('[aria-label="個案狀態管理"] ol').children.length===10);check(await history.locator('li').count()===10,'history previous page retained');}check((await history.innerText()).includes('已確認聯繫安排'),'history reason retained');check(await history.locator('form,select,textarea').count()===0,'tracking no duplicate status entry');
  check(x.errors.length===0,'no browser errors '+x.errors);await page.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const options of [{contact:'contact-none'},{contact:'omitted'},{contact:'contact-no-email'}]){const x=await setup(browser,options);await ready(x.page);check(await x.page.locator('#email').inputValue()==='未提供','missing email safe');if(options.contact!=='contact-no-email')check(await x.page.locator('#contactName').inputValue()==='未提供','no contact fallback');await x.context.close();}
 for(const timezone of ['America/Los_Angeles','Pacific/Kiritimati']){const x=await setup(browser,{timezone});await ready(x.page);check(await x.page.locator('#birthDate').inputValue()==='2020-05-12','pure date '+timezone);await x.context.close();}
 for(const options of [{role:'MEDICAL_STAFF'},{edit:false},{statusWrite:false}]){const x=await setup(browser,options);if(options.role||options.edit===false){check(await x.page.locator('#case-edit-form').isHidden(),'edit role permission denied');}else{await ready(x.page);check(await x.page.locator('#status').isDisabled(),'status permission denied');}check(!x.f.calls.some(c=>['PUT','PATCH'].includes(c.method)),'denied no writes');await x.context.close();}
 for(const status of ['TO_CONTACT','APPOINTED','WAITING_FORM','FORM_COMPLETED','COMPLETED']){const x=await setup(browser,{status});await ready(x.page);const allowed={TO_CONTACT:'APPOINTED',APPOINTED:'WAITING_FORM',FORM_COMPLETED:'COMPLETED'}[status];check((await x.page.locator('#status option').evaluateAll(es=>es.map(e=>e.value))).join(',')===[status,...(allowed?[allowed]:[])].join(','),'only legal transitions '+status);check(await x.page.locator('#status').isDisabled()===!allowed,'automatic/terminal state blocked '+status);if(allowed){await patch(x.page,allowed);await x.page.locator('#case-status-feedback').filter({hasText:'已保存，並已重新載入'}).waitFor();check(x.f.record.caseStatus===allowed,'transition '+status);}await x.context.close();}
 // Independent outcomes, conflict recovery and uncertain results use explicit reads.
 for(const code of [409]){
  const x=await setup(browser),{page,f}=x;await ready(page);f.setPut(code);await page.locator('#childName').fill('衝突保留姓名');await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:code===409?'資料已更新':'無法確認儲存結果'}).waitFor();check(await page.locator('#childName').inputValue()==='衝突保留姓名','failed PUT retains input');await patch(page);await page.locator('#case-status-feedback').filter({hasText:'已保存，並已重新載入'}).waitFor();check(f.record.childName!=='衝突保留姓名'&&f.record.caseStatus==='TO_CONTACT','PUT fail PATCH succeeds separately');f.setPut(0);await page.getByRole('button',{name:'重新載入個案',exact:true}).click();await ready(page);await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:'變更已由服務確認'}).waitFor();check(f.calls.filter(c=>c.method==='PUT').at(-1).body.revision===7,'reload refreshes revision');await x.context.close();
  const y=await setup(browser);await ready(y.page);await y.page.locator('#edit-case-submit').click();await y.page.locator('#case-edit-feedback').filter({hasText:'變更已由服務確認'}).waitFor();y.f.setPatch(code);await patch(y.page);await y.page.locator('#case-status-feedback').filter({hasText:code===409?'資料已變更':'無法確認保存結果'}).waitFor();check(y.f.record.revision===8&&y.f.record.caseStatus==='NEW','PUT success PATCH failure independent');check(await y.page.locator('#case-status-save').isDisabled(),'PATCH failed blocks retry');y.f.setPatch(0);await y.page.locator('#case-status-reload').click();await patch(y.page);await y.page.locator('#case-status-feedback').filter({hasText:'已保存，並已重新載入'}).waitFor();check(y.f.record.caseStatus==='TO_CONTACT','PATCH explicit requery recovery');await y.context.close();
 }
 for(const operation of ['PUT','PUT_GET','PATCH','PATCH_GET']){
  const x=await setup(browser),{page,f}=x;await ready(page);
  if(operation==='PUT'||operation==='PUT_GET'){if(operation==='PUT')f.setPut(503);else f.setGet(503);await page.locator('#edit-case-submit').click();}
  else {await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:'變更已由服務確認'}).waitFor();if(operation==='PATCH')f.setPatch(503);else f.setGet(503);await patch(page);}
  await page.locator('#case-edit-load-feedback').filter({hasText:operation==='PATCH_GET'?'個案狀態已儲存，但重新查詢失敗':operation==='PUT_GET'?'基本資料已儲存，但重新查詢失敗':'結果無法確認'}).waitFor();check(await page.locator('#case-edit-form').isHidden(),'503 revokes permissions and clears form');
  if(operation==='PATCH')check((await page.locator('#case-edit-load-feedback').innerText()).includes('基本資料已儲存'),'separate PUT confirmed, PATCH uncertain');
  f.setPut(0);f.setPatch(0);f.setGet(0);await page.reload();await ready(page);check(f.calls.filter(c=>c.method==='PATCH').length===(operation.startsWith('PUT')?0:1),'reauth requery never retries PATCH');await x.context.close();
 }
 console.log(JSON.stringify({passed,viewports:['1440x900','1024x768','390x844'],database:'none',screenshots:out}));
 }finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
