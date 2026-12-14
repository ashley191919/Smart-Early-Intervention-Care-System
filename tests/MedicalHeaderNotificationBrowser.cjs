'use strict';
// Shared-header integration only: load all real templates/CSS; isolate unrelated page controllers and API writes.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://header-only.invalid';
const pages=['staff-dashboard.html','cases.html','case-create.html','case-detail.html','case-detail-empty.html','case-edit.html','form-assign.html','response-detail.html','invitation-success.html'];
let passed=0;const check=(v,label)=>{assert.ok(v,label);passed++;};
(async()=>{const b=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const actor of [{role:'CASE_MANAGER'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}])for(const width of [1440,390])for(const file of pages){
  const context=await b.newContext({viewport:{width,height:width===390?844:900}}),page=await context.newPage(),calls=[],errors=[];
  await context.addInitScript(actor=>{window.MedicalApiConfig={caseSource:'api'};window.StaffAuth={getCurrentUser:()=>actor,logout:async()=>{window.__logoutCalled=true;}};},actor);
  page.on('pageerror',e=>errors.push(e.message));
  await page.route('**/*',async r=>{const u=new URL(r.request().url());calls.push(u.pathname);if(u.origin!==origin)return r.abort();if(u.pathname.endsWith('.js')&&u.pathname!=='/js/staff-header.js')return r.fulfill({status:200,contentType:'text/javascript',body:''});if(u.pathname.startsWith('/api/'))return r.fulfill({status:503});const f=path.resolve(root,'.'+u.pathname);if(!f.startsWith(root+path.sep))return r.abort();try{return r.fulfill({body:await fs.readFile(f),contentType:{'.html':'text/html','.css':'text/css','.js':'text/javascript','.png':'image/png','.svg':'image/svg+xml'}[path.extname(f)]||'application/octet-stream'});}catch{return r.fulfill({status:404});}});
  await page.goto(origin+'/'+file+'?source=api');await page.waitForFunction(()=>document.querySelector('[data-staff-header]')?.dataset.staffHeaderInitialized==='true');
  // Protected page bodies are out of scope; reveal the existing shell solely to exercise its header.
  await page.locator('[data-staff-protected]').evaluateAll(ns=>ns.forEach(n=>n.hidden=false));
  const bell=page.locator('#staff-notification-toggle'),panel=page.locator('#staff-notification-panel');
  check(await bell.isHidden()&&await bell.boundingBox()===null,file+' bell absent from layout');
  check(await panel.isHidden(),file+' notification panel hidden');
  check(await page.locator('#staff-notification-count').isHidden(),file+' badge hidden');
  await bell.dispatchEvent('click');await bell.dispatchEvent('keydown',{key:'ArrowDown'});
  check(await panel.evaluate(n=>n.hidden)&&await panel.isHidden(),file+' synthetic events cannot open panel');
  await bell.evaluate(n=>n.focus());check(!await bell.evaluate(n=>n===document.activeElement),file+' hidden entry cannot receive focus');
  const user=page.locator('#staff-user-toggle');await user.click();
  check(await page.locator('#staff-user-panel').isVisible(),file+' user menu opens');
  await page.keyboard.press('Escape');check(await page.locator('#staff-user-panel').isHidden()&&await user.evaluate(n=>n===document.activeElement),file+' escape focus');
  await user.press('ArrowDown');check(await page.locator('#staff-user-panel').isVisible(),file+' user keyboard menu');
  await page.locator('#staff-header-logout').click();check(await page.evaluate(()=>window.__logoutCalled===true),file+' existing logout invoked');
  const layout=await page.evaluate(()=>{const h=document.querySelector('[data-staff-header]'),a=h.querySelector('.header-actions'),u=h.querySelector('#staff-user-toggle'),r=a.getBoundingClientRect(),v=u.getBoundingClientRect();return {children:[...a.children].filter(n=>getComputedStyle(n).display!=='none'&&n.getBoundingClientRect().width>0).length,right:r.right,userRight:v.right,userLeft:v.left,userTop:v.top,userBottom:v.bottom,overflow:document.documentElement.scrollWidth>innerWidth};});
  check(!layout.overflow&&layout.userLeft>=0&&layout.userRight<=width&&layout.userTop>=0&&layout.userBottom<=(width===390?844:900),file+' header fits viewport');
  check(Math.abs(layout.right-layout.userRight)<2,file+' no trailing bell space');
  check(!calls.some(p=>p.startsWith('/api/')),file+' header invents no API');check(errors.length===0,file+' no page error');
  await page.setViewportSize({width:1280,height:720});await context.close();
 }
 console.log(JSON.stringify({passed,pages:pages.length,roles:3,viewports:['1440x900','390x844'],scope:'notification header only; no business regression or DB'}));
 }finally{await b.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
