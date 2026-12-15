"use strict";
// Isolated synthetic edit responses. No shared host or database connection.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),fixture=require('./MedicalCaseEditFixture.cjs');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://sensitive-edit.invalid';let passed=0;
const check=(x,label)=>{assert.ok(x,label);passed++;};
async function setup(browser,viewport,denied=false){
 const context=await browser.newContext({viewport}),page=await context.newPage(),f=fixture.create(),writes=[],errors=[];f.permissions.push('case.sensitive.read');page.setDefaultTimeout(6000);page.on('pageerror',()=>errors.push(1));
 const ordinary=()=>({...f.record,childName:'合○成',nationalId:'A*******89',address:'新北市********',primaryContact:{...f.record.primaryContact,displayName:'王○美',phone:'0912******',email:'s***@example.invalid'}});
 await page.route('**/*',async route=>{const req=route.request(),u=new URL(req.url());if(u.origin!==origin)return route.abort();const send=(body,status=200)=>route.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
  if(u.pathname.startsWith('/api/')){
   const method=req.method(),body=req.postDataJSON();if(['PUT','PATCH'].includes(method)){writes.push({pathname:u.pathname,body});check(req.headers()['x-earlycare-csrf']==='synthetic-edit-csrf','existing CSRF transport');}
   if(u.pathname.endsWith('/sensitive'))return send(denied?{}:f.record,denied?403:200);
   if(u.pathname.endsWith('/parent-binding-status'))return send({caseId:f.record.caseId,primaryGuardianId:f.record.primaryContact.guardianId,bindingStatus:'UNBOUND'});
   if(u.pathname.endsWith('/primary-contact')&&method==='PUT'){Object.assign(f.record.primaryContact,body);f.record.primaryContact.revision++;f.record.revision++;return send(ordinary());}
   if(u.pathname==='/api/cases/'+f.record.caseId&&method==='GET')return send(ordinary());
   const r=f.respond(u.pathname,method,body,u.searchParams);if(u.pathname==='/api/cases/'+f.record.caseId&&method==='PUT')return send(ordinary(),r.status);return send(r.body,r.status);
  }
  try{const file=path.resolve(root,'.'+u.pathname);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}
 });
 await page.goto(origin+'/case-edit.html?source=api&caseId='+f.record.caseId);await page.waitForLoadState('networkidle');return {context,page,f,writes,errors};
}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}])for(const denied of [false,true]){
  const x=await setup(browser,viewport,denied),{page:p,f,writes}=x,raw=structuredClone(f.record),contactSave=p.getByRole('button',{name:'儲存主要聯絡人',exact:true});check(await p.locator('#case-edit-form').isVisible(),'editor loaded');check(await p.locator('#nationalId').isDisabled(),'national ID read only');
  if(!denied){
   check(await p.locator('#address').inputValue()===raw.address,'editable address from sensitive API');check(await p.locator('#phone').inputValue()===raw.primaryContact.phone,'editable phone from sensitive API');check(await p.locator('#email').inputValue()===raw.primaryContact.email,'editable email from sensitive API');
   await p.locator('#childName').fill('合成編輯驗收');await p.locator('#edit-case-submit').click();await p.locator('#case-edit-feedback').filter({hasText:'基本資料：已儲存'}).waitFor();
   check(writes.length===1,'single basic save');check(writes[0].body.address===raw.address,'preserve original address');check(!Object.hasOwn(writes[0].body,'nationalId')&&!Object.hasOwn(writes[0].body,'primaryContact'),'no ID or contact fields in basic write');
   check(f.record.primaryContact.phone===raw.primaryContact.phone&&f.record.primaryContact.email===raw.primaryContact.email,'other fields preserved');
   await p.locator('#address').fill('新北市********');await p.locator('#edit-case-submit').click();await p.locator('#case-edit-feedback').filter({hasText:'儲存失敗'}).waitFor();check(writes.length===1,'masked address blocked before PUT');await p.locator('#address').fill(raw.address);
   for(const [id,value]of [['phone','0912******'],['email','s***@example.invalid']]){await p.locator('#'+id).fill(value);await contactSave.click();await p.locator('#case-edit-feedback').filter({hasText:'請確認欄位內容'}).waitFor();check(writes.length===1,'masked contact blocked before PUT');await p.locator('#'+id).fill(raw.primaryContact[id]);}
  }else{
   for(const id of ['childName','address','phone','email'])check(await p.locator('#'+id).isDisabled(),'sensitive failure retains editing restrictions');
   await p.locator('#status').selectOption('TO_CONTACT');await p.locator('#edit-case-submit').click();await p.locator('#case-edit-feedback').filter({hasText:'個案狀態：已儲存'}).waitFor();check(writes.length===1&&writes[0].pathname.endsWith('/status'),'status only never writes masked basic fields');
  }
  await p.locator('#relationship').selectOption('FATHER');await contactSave.click();await p.locator('#case-edit-feedback').filter({hasText:'主要聯絡人已儲存'}).waitFor();const last=writes.at(-1);check(last.pathname.endsWith('/primary-contact'),'relationship saved independently');check(Object.keys(last.body).sort().join(',')==='caseRevision,guardianRevision,relationship','relationship update omits sensitive fields');check(f.record.primaryContact.phone===raw.primaryContact.phone&&f.record.primaryContact.email===raw.primaryContact.email,'relationship save preserves contact data');
  check(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'no horizontal overflow');check(x.errors.length===0,'no browser errors');await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 console.log(JSON.stringify({passed,source:'isolated synthetic',sharedWrites:0}));}finally{await browser.close();}})().catch(e=>{console.error('Sensitive edit acceptance failed ('+e.name+'); raw values suppressed.');console.error(e.stack.split('\n').filter(l=>/^\s+at /.test(l)).join('\n'));process.exitCode=1;});
