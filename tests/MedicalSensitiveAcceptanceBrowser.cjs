"use strict";
// Synthetic-only browser acceptance. Never connects to 5191 or writes shared data.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),fixture=require('./MedicalBasicTabFixture.cjs');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://acceptance.invalid';let passed=0;
const check=(v,label)=>{assert.ok(v,label);passed++;};
async function setup(browser,actor={},viewport={width:1440,height:900},failure=0,ordinaryNationalId=null,ordinaryPatch={}){
 const context=await browser.newContext({viewport}),page=await context.newPage(),f=fixture.create(),errors=[];let reads=0,release=null;
 page.setDefaultTimeout(6000);page.on('pageerror',e=>{errors.push('pageerror');console.log('Page error '+e.name);});
 f.permissions.push('case.sensitive.read');
 await page.route('**/*',async route=>{const req=route.request(),u=new URL(req.url());if(u.origin!==origin)return route.abort();const send=(body,status=200)=>route.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
 if(u.pathname.startsWith('/api/')){
  check(req.method()==='GET','basic disclosure uses GET only');
  if(u.pathname==='/api/auth/me'){const r=f.respond(u.pathname).body;return send({...r,...actor,permissions:f.permissions});}
  if(u.pathname.endsWith('/invitation-eligibility'))return send({canIssue:false,reason:'ALREADY_BOUND',activeInvitationExpiresAtUtc:null});
  if(u.pathname.endsWith('/sensitive')){reads++;if(failure==='delay')await new Promise(resolve=>release=resolve);return send(failure==='empty'?{...f.record,nationalId:null}:f.record,typeof failure==='number'&&failure?failure:200);}
  const r=f.respond(u.pathname,req.method());if(u.pathname==='/api/cases/'+f.record.caseId)r.body={...r.body,nationalId:ordinaryNationalId,address:null,primaryContact:{...r.body.primaryContact,email:null,phone:'0912******'},...ordinaryPatch};
  return send(r.body,r.status);
 }
 try{const file=path.resolve(root,'.'+u.pathname);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}});
 await page.goto(origin+'/case-detail.html?source=api&caseId='+f.record.caseId);await page.locator('#detail-national-id').waitFor();await page.waitForLoadState('networkidle');
 return {context,page,f,errors,reads:()=>reads,release:()=>release?.()};
}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}])for(const actor of [{role:'CASE_MANAGER'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}]){
  console.log('Checking synthetic role '+actor.role+' '+(actor.professionalType||'')+' '+viewport.width);const x=await setup(browser,actor,viewport),p=x.page;check(x.reads()===0,'no automatic sensitive request');check((await p.locator('#detail-national-id').innerText()).includes('已隱匿'),'unknown presence is not missing');
  if(actor.role==='CASE_MANAGER')for(const [id,expected]of [['detail-national-id',x.f.record.nationalId],['detail-address',x.f.record.address],['detail-phone',x.f.record.primaryContact.phone],['detail-email',x.f.record.primaryContact.email]]){
   const button=p.locator('#'+id).locator('..').locator('button');await button.click();await p.waitForLoadState('networkidle');await p.waitForFunction(id=>document.getElementById(id).parentElement.querySelector('button').getAttribute('aria-pressed')==='true',id);check(await p.locator('#'+id).innerText()===expected,'requested field disclosed');check(await p.locator('.detail-sensitive-toggle[aria-pressed=true]').count()===1,'only requested field disclosed');await button.click();check(!(await p.locator('html').innerText()).includes(expected),'hide removes raw value');
  }else{check(await p.locator('.detail-sensitive-toggle:disabled').count()===4,'clinical roles cannot disclose even with synthetic permission');check(x.reads()===0,'clinical roles no disclosure request');}
  check(await p.evaluate(()=>localStorage.length===0&&sessionStorage.length===0),'no browser storage');check(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'document width');check(await p.locator('main').evaluate(e=>e.scrollWidth<=e.clientWidth+1&&e.scrollHeight>=e.clientHeight),'main scroll bounds');check(x.errors.length===0,'no browser errors');await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const actor of [{role:'CASE_MANAGER'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}])for(const [input,expected]of [['A*******89','A*******89'],['**********','**********'],['A123456789','A12*******'],[null,'已隱匿（資料狀態未確認）'],['','已隱匿（資料狀態未確認）'],['A******789','已遮罩']]){
  const x=await setup(browser,actor,undefined,0,input),p=x.page,field=p.locator('#detail-national-id'),button=field.locator('..').locator('button');
  check(await field.innerText()===expected,'ordinary mask safely rendered');check(x.reads()===0,'ordinary display never calls sensitive API');
  if(actor.role==='CASE_MANAGER'){await button.click();await p.waitForFunction(()=>document.querySelector('#detail-national-id').parentElement.querySelector('button').getAttribute('aria-pressed')==='true');check(await field.innerText()===x.f.record.nationalId,'authorized explicit disclosure preserved');await button.click();check(await field.innerText()===expected,'hide restores safe ordinary mask');}
  else check(await button.isDisabled(),'clinical disclosure remains disabled');
  check(await p.evaluate(()=>localStorage.length===0&&sessionStorage.length===0),'no storage of raw values');check(x.errors.length===0,'no browser errors');await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const viewport of [{width:1440,height:900},{width:390,height:844}])for(const actor of [{role:'CASE_MANAGER'},{role:'MEDICAL_STAFF',professionalType:'DOCTOR'},{role:'MEDICAL_STAFF',professionalType:'THERAPIST'}]){
  const base=fixture.create(),masked={nationalId:'A*******89',address:'新北市********',primaryContact:{...base.record.primaryContact,phone:'0912******',email:'s***@example.invalid'}};
  const x=await setup(browser,actor,viewport,0,null,masked),p=x.page,expected={'detail-national-id':masked.nationalId,'detail-address':masked.address,'detail-phone':masked.primaryContact.phone,'detail-email':masked.primaryContact.email};
  const verify=async()=>{for(const [id,value]of Object.entries(expected))check(await p.locator('#'+id).innerText()===value,'backend mask preserved');};await verify();check(x.reads()===0,'no automatic sensitive query');
  if(actor.role==='CASE_MANAGER'){
   for(const id of Object.keys(expected)){const field=p.locator('#'+id),button=field.locator('..').locator('button');await button.click();await p.waitForFunction(id=>document.getElementById(id).parentElement.querySelector('button').getAttribute('aria-pressed')==='true',id);check(!(await field.innerText()).includes('*'),'authorized reveal');await button.click();await verify();}
   const button=p.locator('#detail-address').locator('..').locator('button');await button.click();await p.waitForFunction(()=>document.querySelector('#detail-address').parentElement.querySelector('button').getAttribute('aria-pressed')==='true');await p.evaluate(()=>document.dispatchEvent(new Event('staff-permissions-changed')));await verify();await p.reload();await p.locator('#detail-address').waitFor();await p.waitForLoadState('networkidle');
   await button.click();await p.waitForFunction(()=>document.querySelector('#detail-address').parentElement.querySelector('button').getAttribute('aria-pressed')==='true');await p.evaluate(()=>{Object.defineProperty(document,'hidden',{configurable:true,get:()=>true});document.dispatchEvent(new Event('visibilitychange'));});await verify();
  }else check(await p.locator('.detail-sensitive-toggle:disabled').count()===4,'clinical restrictions preserved');
  await p.reload();await p.locator('#detail-national-id').waitFor();await p.waitForLoadState('networkidle');await verify();check(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'no horizontal overflow');check(x.errors.length===0,'no page errors');await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const address of ['********',null,'新北市*******1']){const x=await setup(browser,{},undefined,0,'A*******89',{address});check(await x.page.locator('#detail-address').innerText()===(address===null?'已隱匿（資料狀態未確認）':address==='********'?address:'已遮罩'),'address all stars/null/invalid');await x.context.close();}
 for(const failure of [403,503,'empty']){const x=await setup(browser,{},undefined,failure);await x.page.locator('#detail-national-id').locator('..').locator('button').click();await x.page.waitForFunction(()=>!document.querySelector('#detail-national-id').parentElement.querySelector('button').disabled);check(await x.page.locator('#detail-national-id').innerText()===(failure===403?'無查閱權限':failure===503?'查詢失敗，請重試':'未提供'),'failure and authoritative null distinct');await x.context.close();}
 const x=await setup(browser,{},undefined,'delay');await x.page.locator('#detail-national-id').locator('..').locator('button').click();await x.page.waitForFunction(()=>document.querySelector('#detail-national-id').textContent==='查詢中…');await x.page.evaluate(()=>window.dispatchEvent(new Event('pagehide')));x.release();await x.page.waitForLoadState('networkidle');check(!(await x.page.locator('html').innerText()).includes(x.f.record.nationalId),'late response after page exit discarded');await x.context.close();
 console.log(JSON.stringify({passed,roles:['CASE_MANAGER','DOCTOR','THERAPIST'],source:'isolated synthetic',sharedWrites:0}));
 }finally{await browser.close();}})().catch(e=>{console.error('Sensitive acceptance failed ('+e.name+'); raw values suppressed.');console.error(e.stack.split('\n').filter(l=>/^\s+at /.test(l)).join('\n'));process.exitCode=1;});
