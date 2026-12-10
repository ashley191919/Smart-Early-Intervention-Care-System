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
async function save(page,text){await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:text}).waitFor();}
async function bounds(page){check(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'document no horizontal overflow');const content=await page.locator('main').evaluate(e=>({w:e.clientWidth,sw:e.scrollWidth,h:e.clientHeight,sh:e.scrollHeight}));check(content.sw<=content.w,'content no horizontal overflow');await page.locator('#edit-case-submit').scrollIntoViewIfNeeded();const b=await page.locator('#edit-case-submit').boundingBox();check(b.x>=0&&b.y>=0&&b.x+b.width<=(await page.viewportSize()).width&&b.y+b.height<=(await page.viewportSize()).height,'save reachable in viewport');return content;}
(async()=>{await fs.mkdir(out,{recursive:true});const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:1024,height:768},{width:390,height:844}]){
  const x=await setup(browser,{},viewport),{page,f}=x;await ready(page);
  check((await page.locator('.create-section h2').allTextContents()).join(',')==='兒童基本資料,主要聯絡人資料,個案管理資訊','original card order');
  for(const [id,value] of Object.entries({childName:f.record.childName,birthDate:'2020-05-12',contactName:'王○美',phone:'0912***000',email:'s***@example.invalid'}))check(await page.locator('#'+id).inputValue()===value,'API maps '+id);
  for(const id of ['nationalId','contactName','relationship','phone','email','priority'])check(await page.locator('#'+id).isDisabled(),'read only '+id);
  check(await page.locator('#relationship option:checked').innerText()==='母親','relationship');
  check(await page.locator('#case-edit-form button').allTextContents().then(t=>t.join(','))==='儲存變更','only one form action button');
  check(await page.locator('#case-status-reason,#case-status-save,#case-status-reload,#case-status-form').count()===0,'no separate status or reason UI');
  check(await page.getByRole('button',{name:'重新載入個案',exact:true}).count()===0,'no visible reload');
  const [left,right]=await Promise.all([page.locator('#status').boundingBox(),page.locator('#priority').boundingBox()]);if(viewport.width>850)check(Math.abs(left.y-right.y)<1&&left.x<right.x,'status and priority side by side');
  check(await page.locator('#priority').inputValue()==='','no invented priority');
  const html=await page.locator('html').evaluate(e=>e.outerHTML);for(const value of [f.record.primaryContact.phone,f.record.primaryContact.email])check(!html.includes(value),'unmasked contact absent');
  const size=await bounds(page);if(viewport.width===1440){
   await page.locator('main').evaluate(e=>e.scrollTop=0);await page.screenshot({path:path.join(out,'case-edit-1440-top.png')});await page.locator('#edit-case-submit').scrollIntoViewIfNeeded();await page.screenshot({path:path.join(out,'case-edit-1440-bottom.png')});
   await page.addStyleTag({content:'html,body,.dashboard-shell,.page-area {height:auto!important;overflow:visible!important} main.dashboard-content {flex:none!important;height:auto!important;overflow:visible!important}'}).then(async style=>{await page.screenshot({path:path.join(out,'case-edit-1440-full.png'),fullPage:true});await style.evaluate(e=>e.remove());});check(size.sh>size.h,'long form scrolls inside main');
  }
  await save(page,'未變更');check(!f.calls.some(c=>['PUT','PATCH'].includes(c.method)),'unchanged never writes');
  await page.locator('#childName').fill('基本修改');await save(page,'基本資料：已儲存');check(f.calls.filter(c=>c.method==='PUT').length===1&&!f.calls.some(c=>c.method==='PATCH'),'basic-only PUT');
  await page.locator('#status').selectOption('TO_CONTACT');await save(page,'個案狀態：已儲存');check(f.calls.filter(c=>c.method==='PUT').length===1&&f.calls.filter(c=>c.method==='PATCH').length===1,'status-only PATCH');check(f.history[0].reason===null,'no fabricated reason');
  await page.locator('#childName').fill('兩項修改');await page.locator('#status').selectOption('APPOINTED');await save(page,'個案狀態：已儲存');check(f.calls.filter(c=>c.method==='PUT').length===2&&f.calls.filter(c=>c.method==='PATCH').length===2,'combined saves each once');
  await save(page,'未變更');check(f.calls.filter(c=>['PUT','PATCH'].includes(c.method)).length===4,'success never repeats');
  const put=f.calls.find(c=>c.method==='PUT');check(Object.keys(put.body).sort().join(',')==='address,birthDate,childName,revision,sex','PUT allowlist');check(f.record.primaryContact.phone==='0912000000','contact preserved');
  check(await page.locator('#edit-cancel-link').getAttribute('href')===await page.locator('#edit-back-link').getAttribute('href'),'cancel/back same route');await page.locator('#edit-cancel-link').click();await page.waitForLoadState('networkidle');await page.getByRole('tab',{name:'追蹤紀錄',exact:true}).click();const history=page.getByRole('region',{name:'個案狀態管理'});check(await history.locator('li').count()===2,'history retained');check(await history.locator('form,select,textarea').count()===0,'tracking stays read only');
  check(x.errors.length===0,'no page errors '+x.errors);await page.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const failed of ['PUT','PATCH']){
  const x=await setup(browser),{page,f}=x;await ready(page);if(failed==='PUT')f.setPut(400);else f.setPatch(400);
  await page.locator('#childName').fill('保留輸入');await page.locator('#status').selectOption('TO_CONTACT');await save(page,'儲存失敗');
  check((await page.locator('#case-edit-feedback').innerText()).includes(failed==='PUT'?'個案狀態：已儲存':'基本資料：已儲存'),'partial success accurate '+failed);check(await page.locator('#childName').inputValue()==='保留輸入','pending draft preserved');
  f.setPut(0);f.setPatch(0);await save(page,failed==='PUT'?'基本資料：已儲存':'個案狀態：已儲存');check(f.calls.filter(c=>c.method===failed).length===2,'failed operation retried');check(f.calls.filter(c=>c.method===(failed==='PUT'?'PATCH':'PUT')).length===1,'successful operation not repeated');await x.context.close();
 }
 for(const failed of ['PUT','PATCH']){
  const x=await setup(browser),{page,f}=x;await ready(page);if(failed==='PUT')f.record.revision=12;else f.setPatch(409);
  await page.locator('#childName').fill('衝突待處理');await page.locator('#status').selectOption('TO_CONTACT');await save(page,'資料已變更');const writes=()=>f.calls.filter(c=>['PUT','PATCH'].includes(c.method)).length,count=writes();
  page.once('dialog',async dialog=>{check(dialog.type()==='confirm'&&dialog.message().includes('取代目前尚未儲存'),'confirm explains draft replacement');await dialog.dismiss();});await page.locator('#edit-case-submit').click();check(writes()===count&&await page.locator('#childName').inputValue()==='衝突待處理','cancel requery preserves draft and writes nothing');
  f.setPatch(0);page.once('dialog',d=>d.accept());await save(page,'已重新查詢最新資料');check(writes()===count,'confirmed recovery reads only');await save(page,'未變更');check(writes()===count,'recovery never replays saved changes');
  await page.locator('#childName').fill('重查後修改');await save(page,'基本資料：已儲存');check(f.calls.filter(c=>c.method==='PUT').at(-1).body.revision===(failed==='PUT'?12:8),'fresh revision after recovery');await x.context.close();
 }
 for(const options of [{status:'WAITING_FORM'},{status:'COMPLETED'},{statusWrite:false},{role:'MEDICAL_STAFF'},{edit:false}]){const x=await setup(browser,options);if(options.role||options.edit===false)check(await x.page.locator('#case-edit-form').isHidden(),'role/edit permission denied');else{await ready(x.page);check(await x.page.locator('#status').isDisabled(),'automatic/terminal/permission denied');}check(!x.f.calls.some(c=>['PUT','PATCH'].includes(c.method)),'denied no writes');await x.context.close();}
 for(const options of [{contact:'contact-none'},{contact:'omitted'},{contact:'contact-no-email'},{timezone:'America/Los_Angeles'},{timezone:'Pacific/Kiritimati'}]){const x=await setup(browser,options);await ready(x.page);if(options.contact)check(await x.page.locator('#email').inputValue()==='未提供','missing contact safe');check(await x.page.locator('#birthDate').inputValue()==='2020-05-12','pure date preserved');await x.context.close();}
 for(const operation of ['PUT','PUT_GET','PATCH','PATCH_GET']){
  const x=await setup(browser),{page,f}=x;await ready(page);await page.locator('#childName').fill('錯誤結果驗證');await page.locator('#status').selectOption('TO_CONTACT');
  if(operation==='PUT')f.setPut(503);if(operation==='PUT_GET')f.setGet(503);if(operation==='PATCH')f.setPatch(503);
  if(operation==='PATCH_GET'){const respond=f.respond;f.respond=(p,m,b,q)=>{const r=respond(p,m,b,q);if(m==='PATCH')f.setGet(503);return r;};}
  await page.locator('#edit-case-submit').click();await page.locator('#case-edit-load-feedback').filter({hasText:'請重新登入'}).waitFor();const text=await page.locator('#case-edit-load-feedback').innerText();check(await page.locator('#case-edit-form').isHidden(),'503 retains auth revocation');
  if(operation!=='PUT')check(text.includes('基本資料：已儲存'),'confirmed PUT retained '+operation);if(operation==='PATCH_GET')check(text.includes('個案狀態：已儲存'),'confirmed PATCH retained');
  if(operation==='PUT'||operation==='PUT_GET')check(!f.calls.some(c=>c.method==='PATCH'),'uncertain PUT prevents following PATCH');const writes=f.calls.filter(c=>['PUT','PATCH'].includes(c.method)).length;
  f.setPut(0);f.setPatch(0);f.setGet(0);await page.reload();await ready(page);await save(page,'未變更');check(f.calls.filter(c=>['PUT','PATCH'].includes(c.method)).length===writes,'reauth reads do not retry writes');await x.context.close();
 }
 console.log(JSON.stringify({passed,viewports:['1440x900','1024x768','390x844'],database:'none',screenshots:out}));
 }finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
