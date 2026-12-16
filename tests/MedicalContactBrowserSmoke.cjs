'use strict';
// Static smoke checks for the existing v2 entry. The upstream browser
// scenario also requires preview servers outside the selected change set.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const html = fs.readFileSync(path.join(root, 'case-create.html'), 'utf8');

test('create sidebar exposes the dashboard, cases, and current create page', () => {
  assert.match(html, /class="sidebar"/);
  assert.match(html, /<a[^>]+href="staff-dashboard\.html"/);
  assert.match(html, /<a[^>]+href="cases\.html"/);
  assert.match(html, /<a[^>]+href="case-create\.html"[^>]+aria-current="page"/);
  assert.match(html, /src="js\/staff-header\.js"/);
});

test('create page retains both Guardian modes and the paginated picker', () => {
  assert.match(html, /name="contactMode" value="new"/);
  assert.match(html, /name="contactMode" value="existing"/);
  for (const id of ['contacts-previous', 'contacts-next', 'contact-page-number']) {
    assert.ok(html.includes('id="' + id + '"'));
  }
});

test('masked Guardian picker browser: mixed page, search, paging, selection, confirmed create and detail navigation', {skip:!process.env.MEDICAL_PLAYWRIGHT_MODULE}, async()=>{
 const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE),{createMaskedContactFixture}=require('./MedicalCaseCreateFixtures.cjs');
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});let checks=0;const check=(value,label)=>{assert.ok(value,label);checks++;};
 try{for(const viewport of [{width:1440,height:900},{width:390,height:844}]){
  const context=await browser.newContext({viewport}),page=await context.newPage(),fixture=createMaskedContactFixture(),errors=[];let successObserved=false;await page.exposeFunction('observeCreateSuccess',()=>{successObserved=true;});await page.addInitScript(()=>document.addEventListener('DOMContentLoaded',()=>{const field=document.getElementById('case-create-feedback');if(field)new MutationObserver(()=>{if(field.textContent.includes('已建立個案，正在開啟詳細資料。'))void window.observeCreateSuccess();}).observe(field,{childList:true,subtree:true,characterData:true});}));page.on('pageerror',()=>errors.push(1));page.setDefaultTimeout(6000);
  await page.route('**/*',async route=>{const req=route.request(),u=new URL(req.url());if(u.origin!=='https://contact-fixture.invalid')return route.abort();if(u.pathname.startsWith('/api/')){const r=fixture.respond(u.href,req.method(),req.postDataJSON(),req.headers());return route.fulfill({status:r.status,headers:{'Content-Type':'application/json',...r.headers},body:JSON.stringify(r.body)});}try{const file=path.resolve(root,'.'+u.pathname);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:fs.readFileSync(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}});
  await page.goto('https://contact-fixture.invalid/case-create.html?source=api');await page.locator('#create-case-submit:enabled').waitFor();await page.locator('input[name=contactMode][value=existing]').check();await page.locator('#choose-contact').click();await page.locator('#contact-list li').first().waitFor();check(await page.locator('#contact-list li').count()===20,'mixed first page loaded');check((await page.locator('#contact-list li').nth(1).innerText()).includes('******'),'full mask displayed verbatim');
  await page.locator('#contact-page-search').fill('全遮罩');check(await page.locator('#contact-list li').count()===1,'current-page name search');await page.locator('#contact-page-search').fill('******');check(await page.locator('#contact-list li').count()===20,'mask search');await page.locator('#contacts-next').click();await page.locator('#contact-page-number').filter({hasText:'第 2 頁'}).waitFor();check(await page.locator('#contact-list li').count()===1,'second page');check((await page.locator('#contact-list').innerText()).includes('第二頁'),'page content');await page.locator('#contacts-previous').click();await page.locator('#contact-page-number').filter({hasText:'第 1 頁'}).waitFor();await page.locator('#contact-page-search').fill('全遮罩');await page.locator('#contact-list button').click();check(!await page.locator('#contact-picker').isVisible(),'selection closes picker');check((await page.locator('#selected-contact').innerText()).includes('******'),'selected summary preserves mask');await page.locator('#existingRelationship').selectOption('mother');
  for(const [id,value]of [['childName','合成建案測試'],['birthDate','2021-05-12'],['nationalId','A123456789']])await page.locator('#'+id).fill(value);await page.locator('#gender').selectOption('male');
  check(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'document fits');await page.locator('#create-case-submit').click();await page.waitForURL('**/case-detail.html?source=api&caseId=*');await page.locator('#detail-phone').waitFor();await page.waitForLoadState('networkidle');const posts=fixture.calls.filter(c=>c.method==='POST'&&c.path==='/api/cases');check(posts.length===1,'single create request');check(posts[0].headers['x-earlycare-csrf']==='synthetic-contact-csrf','CSRF preserved');assert.deepEqual(posts[0].body.existingPrimaryContact,{guardianId:fixture.guardians[1].guardianId,revision:fixture.guardians[1].revision,relationship:'MOTHER'});checks++;check(!Object.hasOwn(posts[0].body,'primaryContact')&&!Object.hasOwn(posts[0].body.existingPrimaryContact,'phone')&&!Object.hasOwn(posts[0].body.existingPrimaryContact,'email'),'no invented or copied contact fields');check(successObserved,'confirmed create success message observed before navigation');check(await page.locator('#detail-phone').innerText()==='******','detail preserves six-star phone');check(await page.locator('#detail-national-id').innerText()==='A*******89','detail preserves national ID mask');check((await page.locator('main').innerText()).includes('母親'),'detail preserves relationship');check(await page.locator('.detail-sensitive-toggle:disabled').count()===4,'no sensitive permission is inferred from mask compatibility');check(!fixture.calls.some(c=>c.path.endsWith('/sensitive')),'no sensitive data request is added');check(!(await page.locator('html').evaluate(e=>e.outerHTML)).includes('A123456789'),'full synthetic national ID absent from detail DOM');await page.reload();await page.locator('#detail-phone').waitFor();check(await page.locator('#detail-phone').innerText()==='******','reload preserves masked detail');check(errors.length===0,'no JavaScript errors');await page.setViewportSize({width:1280,height:720});await context.close();
 }
 // Role gate remains on the existing page/controller; no permission is broadened.
 const context=await browser.newContext(),page=await context.newPage();await page.route('**/*',async route=>{const u=new URL(route.request().url());if(u.pathname==='/api/auth/me')return route.fulfill({contentType:'application/json',body:JSON.stringify(createMaskedContactFixture({role:'MEDICAL_STAFF'}).identity)});if(u.pathname.startsWith('/api/'))return route.fulfill({status:404,body:'{}'});try{const file=path.resolve(root,'.'+u.pathname);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:fs.readFileSync(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}});await page.goto('https://contact-fixture.invalid/case-create.html?source=api');await page.waitForLoadState('networkidle');check(await page.locator('#create-case-submit').isDisabled(),'clinical role cannot create');await context.close();
 console.log(JSON.stringify({browserChecks:checks,source:'isolated synthetic',sharedWrites:0,confirmedCreate:true}));
 }finally{await browser.close();}
});
