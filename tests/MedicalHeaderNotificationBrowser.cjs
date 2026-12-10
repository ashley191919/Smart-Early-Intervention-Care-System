'use strict';
// Shared-header integration only: load all real templates/CSS; isolate unrelated page controllers and API writes.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://header-only.invalid';
const pages=['staff-dashboard.html','cases.html','case-create.html','case-detail.html','case-detail-empty.html','case-edit.html','form-assign.html','response-detail.html','invitation-success.html'];
let passed=0;const check=(v,label)=>{assert.ok(v,label);passed++;};
(async()=>{const b=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const width of [1440,390])for(const file of pages){
  const context=await b.newContext({viewport:{width,height:900}}),page=await context.newPage(),calls=[],errors=[];
  await context.addInitScript(()=>{window.MedicalApiConfig={caseSource:'api'};window.StaffAuth={getCurrentUser:()=>({role:'CASE_MANAGER'}),logout:async()=>{throw Error('合成登出失敗');}};});
  page.on('pageerror',e=>errors.push(e.message));
  await page.route('**/*',async r=>{const u=new URL(r.request().url());calls.push(u.pathname);if(u.origin!==origin)return r.abort();if(u.pathname.endsWith('.js')&&u.pathname!=='/js/staff-header.js')return r.fulfill({status:200,contentType:'text/javascript',body:''});if(u.pathname.startsWith('/api/'))return r.fulfill({status:503});const f=path.resolve(root,'.'+u.pathname);if(!f.startsWith(root+path.sep))return r.abort();try{return r.fulfill({body:await fs.readFile(f),contentType:{'.html':'text/html','.css':'text/css','.js':'text/javascript','.png':'image/png','.svg':'image/svg+xml'}[path.extname(f)]||'application/octet-stream'});}catch{return r.fulfill({status:404});}});
  await page.goto(origin+'/'+file+'?source=api');await page.waitForFunction(()=>document.querySelector('[data-staff-header]')?.dataset.staffHeaderInitialized==='true');
  // Protected page bodies are out of scope; reveal the existing shell solely to exercise its header.
  await page.locator('[data-staff-protected]').evaluateAll(ns=>ns.forEach(n=>n.hidden=false));
  const bell=page.locator('#staff-notification-toggle'),panel=page.locator('#staff-notification-panel');
  const before=await bell.boundingBox();await bell.click();
  check(await panel.isVisible(),file+' opens');check((await panel.innerText()).includes('通知功能尚未啟用'),file+' unavailable');
  check(!/Demo|沒有.*通知|沒有待處理|共.*項/.test(await panel.innerText()),file+' no misleading copy');
  check(await page.locator('#staff-notification-list li').count()===0,file+' no synthetic contents');
  check(await page.locator('#staff-notification-count').isHidden()&&await page.locator('#staff-overdue-count').isHidden(),file+' no badges');
  check(await page.locator('#staff-notification-count').textContent()==='',file+' no retained zero');
  check(!/共|\d/.test(await bell.getAttribute('aria-label')),file+' no announced count');
  const rect=await panel.boundingBox();check(rect.x>=0&&rect.y>=0&&rect.x+rect.width<=width&&rect.y+rect.height<=900,file+' panel fits');
  check(JSON.stringify(before)===JSON.stringify(await bell.boundingBox()),file+' icon geometry stable');
  await page.keyboard.press('Escape');check(await panel.isHidden()&&await bell.evaluate(n=>n===document.activeElement),file+' escape focus');
  await bell.press('ArrowDown');check(await panel.isVisible(),file+' keyboard opens');
  await page.locator('#staff-user-toggle').click();check(await panel.isHidden()&&await page.locator('#staff-user-panel').isVisible(),file+' menus exclusive');
  await page.locator('#staff-header-logout').click();check((await page.locator('#staff-header-logout-feedback').innerText()).includes('合成登出失敗'),file+' logout feedback retained');
  check(!calls.some(p=>p.startsWith('/api/')),file+' header invents no API');check(errors.length===0,file+' no page error');
  await page.setViewportSize({width:1280,height:720});await context.close();
 }
 // Unconfigured legacy template must also be safe; explicit synthetic fixture remains usable.
 for(const fixture of [false,true]){const c=await b.newContext({viewport:{width:1440,height:900}}),p=await c.newPage();await p.setContent(await fs.readFile(path.join(root,'invitation-success.html'),'utf8'));await p.evaluate(active=>{if(active)window.MedicalDemoAccess={active:true,can:()=>true};},fixture);await p.addScriptTag({path:path.join(root,'js/staff-header.js')});await p.locator('#staff-notification-toggle').click();check((await p.locator('#staff-notification-empty').textContent()==='通知功能尚未啟用')===!fixture,'unconfigured safe / explicit fixture preserved');check(await p.locator('#staff-notification-list li').count()===(fixture?5:0),'fixture data intact');await c.close();}
 console.log(JSON.stringify({passed,pages:pages.length,viewports:[1440,390],scope:'notification header only; no business regression or DB'}));
 }finally{await b.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
