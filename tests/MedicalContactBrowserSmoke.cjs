"use strict";
// Loopback fixture only: no shared Host, database or real staff credentials.
const assert=require('node:assert/strict'), fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {spawn}=require('node:child_process');
const {createExistingContactPreviewServer}=require('./MedicalExistingContactPreviewServer.cjs');
const temporary=fs.mkdtempSync(path.join(os.tmpdir(),'medical-contact-browser-'));
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const server=createExistingContactPreviewServer();
const roleHandler=require('./MedicalRolePreviewServer.cjs').createRolePreviewServer().listeners('request')[0];
const {actor}=require('./MedicalCaseCreateFixtures.cjs');
let sessionRole='CASE_MANAGER', sessionStatus=200;
const httpCalls=[];
const baseline=require('node:http').createServer((req,res)=>{
 const pathname=new URL(req.url,'http://isolated.invalid').pathname;
 if(pathname.startsWith('/api/'))httpCalls.push({path:pathname,method:req.method});
 if(pathname==='/api/auth/me'){
   res.writeHead(sessionStatus,{'Content-Type':'application/json','Cache-Control':'no-store'});
   res.end(JSON.stringify(sessionStatus===200?{...actor,role:sessionRole}:{code:'UNAUTHENTICATED'}));return;
 }
 roleHandler(req,res);
});
const apiFixture=require('./MedicalPhase1PreviewServer.cjs').createPhase1Server();
const {form}=require('./MedicalExistingContactFixtures.js');
class CDP{
  constructor(socket){this.socket=socket;this.next=1;this.pending=new Map();this.errors=[];
    socket.addEventListener('message',event=>{const message=JSON.parse(event.data);
      if(message.id){const pending=this.pending.get(message.id);this.pending.delete(message.id);
        if(!pending)return;clearTimeout(pending.timeout);
        if(message.error)pending.reject(new Error(message.error.message));else pending.resolve(message.result);}
      if(message.method==='Runtime.exceptionThrown')this.errors.push(message.params.exceptionDetails.exception?.description||message.params.exceptionDetails.text);
    });
  }
  send(method,params={}){return new Promise((resolve,reject)=>{const id=this.next++;
    const timeout=setTimeout(()=>{this.pending.delete(id);reject(new Error('Browser command timeout: '+method));},10000);
    this.pending.set(id,{resolve,reject,timeout});this.socket.send(JSON.stringify({id,method,params}));});}
  async evaluate(expression){const result=await this.send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
    if(result.exceptionDetails)throw new Error(result.exceptionDetails.exception?.description||result.exceptionDetails.text);return result.result.value;}
  async until(expression){for(let i=0;i<160;i++){if(await this.evaluate(expression))return;await sleep(40);}throw new Error('UI timeout: '+expression);}
  async screenshot(name){const result=await this.send('Page.captureScreenshot',{format:'png',captureBeyondViewport:false});
    fs.writeFileSync(path.join(temporary,name+'.png'),Buffer.from(result.data,'base64'));}
}
let processHandle,cdp;
(async()=>{
 await new Promise(r=>server.listen(0,'127.0.0.1',r)); const port=server.address().port;
  const edge=process.env.MEDICAL_TEST_BROWSER||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
  processHandle=spawn(edge,['--headless=new','--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','--disable-extensions',
    '--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+path.join(temporary,'profile'),'about:blank'],{windowsHide:true,stdio:'ignore'});
  let launchError;processHandle.on('error',error=>launchError=error);
  const active=path.join(temporary,'profile','DevToolsActivePort');
  for(let i=0;i<200&&!fs.existsSync(active);i++){if(launchError)throw launchError;await sleep(50);}
  if(!fs.existsSync(active))throw new Error('Isolated headless browser did not start.');
  const debugPort=fs.readFileSync(active,'utf8').split('\n')[0];
  const target=await(await fetch(`http://127.0.0.1:${debugPort}/json/new?about:blank`,{method:'PUT'})).json();
  const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
  cdp=new CDP(socket);await cdp.send('Page.enable');await cdp.send('Runtime.enable');
  await cdp.send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});


 const origin=`http://127.0.0.1:${port}`;
 await new Promise(r=>baseline.listen(0,'127.0.0.1',r));
 const baselineOrigin=`http://127.0.0.1:${baseline.address().port}`;
 const open=async(url)=>{await cdp.send('Page.navigate',{url});await cdp.until('!!window.MedicalCreateContacts');};
 const click=selector=>cdp.evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
 const set=async(selector,value)=>cdp.evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});e.value=${JSON.stringify(value)};e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));})()`);
 const check=async(expression)=>assert.equal(await cdp.evaluate(expression),true,expression);
 const fill=async(existing=false)=>{for(const [id,value] of Object.entries(form)){
   if(existing && ['contactName','relationship','phone','email'].includes(id))continue;
   await set('#'+id,value);
 }};
 const geometry=async(name,picker=false)=>{
   const value=await cdp.evaluate(`(()=>{const d=document.documentElement,p=document.querySelector('#contact-picker'),r=p?.getBoundingClientRect();
   const content=document.querySelector('main');return {width:innerWidth,height:innerHeight,scrollWidth:d.scrollWidth,scrollHeight:d.scrollHeight,
   contentHeight:content?.clientHeight,contentScroll:content?.scrollHeight,dialog:p?.open?{left:r.left,top:r.top,right:r.right,bottom:r.bottom}:null};})()`);
   assert(value.scrollWidth<=value.width,name+' horizontal overflow');
   if(picker){assert(value.dialog,name+' dialog missing');assert(value.dialog.left>=0&&value.dialog.top>=0&&value.dialog.right<=value.width&&value.dialog.bottom<=value.height,name+' dialog boundary');}
   console.log(name+': '+JSON.stringify(value));await cdp.screenshot(name);
 };
 // No Guardian source: existing selection must not lead into a dead end; new contact remains usable.
 await open(baselineOrigin+'/case-create.html?previewActor=manager');
 await check(`document.querySelector('[value=existing]').disabled && !document.querySelector('#contact-selection-unavailable').hidden && !document.querySelector('#contactName').disabled`);
 await fill();await click('#create-case-submit');
 await check(`document.querySelector('#case-create-feedback').textContent==='\u8cc7\u6599\u6aa2\u67e5\u5b8c\u6210\u3002'`);
 await geometry('source-unavailable-1440');
 // Actual isolated picker, current-page search, pagination and relationship selection.
 await open(origin+'/case-create.html?previewActor=manager');
 await click('[name=contactMode][value=existing]');await click('#choose-contact');
 await cdp.until('document.querySelectorAll("#contact-list li").length===20');
 await geometry('picker-1440',true);
 await set('#contact-page-search','0980000023');await check(`document.querySelectorAll('#contact-list li').length===0`);
 await click('#contacts-next');await cdp.until('document.querySelectorAll("#contact-list li").length===3');
 await check(`document.querySelector('#contact-page-search').value===''`);
 await click('#contact-list li:last-child button');
 await check(`!document.querySelector('#contact-picker').open && document.querySelector('#existingRelationship').value==='' && document.querySelector('#contactName').disabled`);
 await set('#existingRelationship','grandparent');await fill(true);await click('#create-case-submit');
 await cdp.until('!!document.querySelector("#uc02-isolated-receipt")');
 await check(`document.querySelector('#uc02-isolated-receipt').textContent.includes('0980***023')`);
 // New Guardian still uses the original nested submission, optional Email/address remain empty.
 await open(origin+'/case-create.html?previewActor=manager');await fill();await click('#create-case-submit');
 await cdp.until('!!document.querySelector("#uc02-isolated-receipt")');
 await check(`document.querySelector('#uc02-isolated-receipt').textContent.includes('0912***000')`);
 // Mobile picker and empty state; full form is allowed to scroll vertically.
 await cdp.send('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true});
 await open(origin+'/case-create.html?previewActor=manager');await geometry('create-390');
 await click('[name=contactMode][value=existing]');await click('#choose-contact');
 await cdp.until('document.querySelectorAll("#contact-list li").length===20');await geometry('picker-390',true);
 await click('#close-contact-picker');await check(`!document.querySelector('#contact-picker').open`);
 await open(origin+'/case-create.html?previewActor=manager&contactScenario=empty');
 await click('[name=contactMode][value=existing]');await click('#choose-contact');
 await cdp.until(`document.querySelector('#contact-list-status').textContent==='\u6b64\u9801\u6c92\u6709\u806f\u7d61\u4eba'`);await geometry('empty-picker-390',true);
 // The only questionnaire result page retains disabled Excel and has no Word entry.
 const task=JSON.parse(fs.readFileSync(path.join(__dirname,'../EarlyInterventionCare.Api/Development/MedicalDemoFixture.json'),'utf8'));
 const resultUrl=baselineOrigin+'/response-detail.html?'+new URLSearchParams({previewActor:'manager',taskId:task.id,caseId:task.caseId,source:'medical-demo'});
 for(const [width,height] of [[1440,900],[390,844]]){
   await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});
   await cdp.send('Page.navigate',{url:resultUrl});await cdp.until(`document.querySelector('#response-record')?.hidden===false`);
   await check(`document.querySelectorAll('.response-export button').length===1 && document.querySelector('.response-export button').disabled && document.querySelector('.response-export button').textContent==='\u532f\u51fa Excel'`);
   await cdp.evaluate(`document.querySelector('.response-export').scrollIntoView({block:'nearest'})`);
   await geometry('result-'+width);
   await check(`(()=>{const r=document.querySelector('.response-export button').getBoundingClientRect();return r.top>=0&&r.bottom<=innerHeight&&r.left>=0&&r.right<=innerWidth})()`);
 }
 // API URLs never receive isolated Guardian/Case data; real endpoints on this host are closed.
 await open(origin+'/case-create.html?source=api');
 await check(`!window.MedicalCaseCreatePreview && document.querySelector('#choose-contact').disabled && document.querySelector('#create-case-submit').disabled`);
 assert.equal((await fetch(origin+'/api/guardians')).status,503);
 // HTTP transport rejection must not prevent the independently authenticated sidebar.
 for(const [width,height] of [[1440,900],[390,844]]){
   await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});
   await cdp.send('Page.navigate',{url:baselineOrigin+'/cases.html?source=api'});
   await cdp.until(`window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER' && document.querySelector('.main-nav a[href="case-create.html?source=api"]')?.hidden===false`);
   await click('.main-nav a[href="case-create.html?source=api"]');
   await cdp.until(`!!window.MedicalCreateContacts && window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER'`);
   await check(`document.querySelector('#case-create-feedback').textContent.includes('HTTPS') && document.querySelector('#create-case-submit').disabled && !window.MedicalCaseCreateApi`);
   await check(`(()=>{const a=document.querySelector('.main-nav a[href="case-create.html?source=api"]');return !a.hidden && a.classList.contains('is-active') && a.getAttribute('aria-current')==='page'})()`);
   assert.deepEqual(await cdp.evaluate(`[...document.querySelectorAll('.main-nav a')].map(a=>a.textContent.trim())`),['總覽','個案管理','新增個案']);
   assert.equal(await cdp.evaluate(`document.querySelectorAll('script[src*="/staff-auth.js"]').length`),1);
   await geometry('http-create-sidebar-'+width);
   await click('.main-nav a[href="staff-dashboard.html?source=api"]');
   await cdp.until(`window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER' && !!document.querySelector('#dashboard-title')`);
   await check(`document.querySelector('.main-nav a[aria-current="page"]').getAttribute('href')==='staff-dashboard.html?source=api'`);
   await click('.main-nav a[href="cases.html?source=api"]');
   await cdp.until(`window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER' && !!document.querySelector('#cases-title')`);
 }
 sessionRole='MEDICAL_STAFF';
 await open(baselineOrigin+'/case-create.html?source=api');
 await cdp.until(`window.StaffAuth?.getCurrentUser()?.role==='MEDICAL_STAFF'`);
 await check(`document.querySelector('.main-nav a[href="case-create.html?source=api"]').hidden && document.querySelector('#create-case-submit').disabled && !window.MedicalCaseCreateApi`);
 sessionStatus=401;
 await cdp.send('Page.navigate',{url:baselineOrigin+'/case-create.html?source=api'});
 await cdp.until(`location.pathname.endsWith('/staff-login.html')`);
 await check(`!document.querySelector('.main-nav a[href*="case-create.html"]') && !window.MedicalCaseCreateApi`);
 assert.equal(httpCalls.some(call=>call.path==='/api/cases'&&call.method==='POST'),false);
 sessionStatus=200;sessionRole='CASE_MANAGER';
 // API consumer over real loopback HTTP with the existing test-only logical HTTPS adapter.
 // This does not establish production Cookie authentication, authorization or MySQL persistence.
 await new Promise(r=>apiFixture.server.listen(0,'127.0.0.1',r));
 const apiOrigin=`http://127.0.0.1:${apiFixture.server.address().port}`;
 for(const mode of ['existing','new']){
   await open(apiOrigin+'/case-create.html?source=api');
   await cdp.until(`window.MedicalCaseCreateApi?.canCreate()===true`);
   if(mode==='existing'){
     await click('[name=contactMode][value=existing]');await click('#choose-contact');
     await cdp.until('document.querySelectorAll("#contact-list li").length===20');
     await geometry('api-picker-390',true);
     await click('#contact-list li button');await set('#existingRelationship','caregiver');
   }
   await fill(mode==='existing');await click('#create-case-submit');
   await cdp.until(`location.pathname.endsWith('/case-detail.html')`);
 }
 assert.equal(apiFixture.created.size,2);
 const created=[...apiFixture.created.values()];
 assert.equal(created[0].primaryContact.revision,7);
 assert.equal(created[0].primaryContact.relationship,'CAREGIVER');
 assert.equal(created[1].primaryContact.displayName,form.contactName);
 assert.equal(apiFixture.calls.filter(c=>c.method==='POST'&&c.path==='/api/cases').length,2);
 assert.deepEqual(cdp.errors,[]);
 console.log('PASS: picker/search/page/relationship/new Guardian/disabled states/RWD/isolation; artifacts '+temporary);

})().catch(e=>{console.error(e);process.exitCode=1;}).finally(async()=>{
 if(cdp){await cdp.send('Emulation.clearDeviceMetricsOverride').catch(()=>{});cdp.socket.close();}
 if(processHandle)processHandle.kill(); await new Promise(r=>server.close(r));
 if(baseline.listening)await new Promise(r=>baseline.close(r));
 if(apiFixture.server.listening){apiFixture.server.closeAllConnections();await new Promise(r=>apiFixture.server.close(r));}
});
