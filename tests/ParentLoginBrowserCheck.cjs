// Opt-in real Chrome acceptance against CaseGuardianHarness's disposable Email fixture.
// Start --serve-email-browser-fixture --parent-login-acceptance on 127.0.0.1:5183.
// Test-only sender and synthetic invitations; no real mailbox, shared MySQL or production JWT.
'use strict';
const {spawn}=require('node:child_process'),fs=require('node:fs'),path=require('node:path'),os=require('node:os'),assert=require('node:assert/strict');
(async()=>{
 const out=fs.mkdtempSync(path.join(os.tmpdir(),'earlycare-parent-login-acceptance-'));
 const chrome=process.env.EARLYCARE_TEST_CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe';
 const base='http://127.0.0.1:5183';
 assert(fs.existsSync(chrome),'Installed Chrome required');
 const browser=spawn(chrome,['--headless=new','--remote-debugging-port=0','--user-data-dir='+path.join(out,'profile'),'--no-first-run','--no-default-browser-check','about:blank'],{windowsHide:true,stdio:['ignore','ignore','pipe']});
 const evidence=[],events=[],pending=new Map();let socket,endpoint='',sequence=0,session,pass=0,send,evaluate,stage='startup';
 const delay=ms=>new Promise(r=>setTimeout(r,ms));
 const check=(ok,label)=>{assert(ok,label);pass++;evidence.push({label,result:'PASS'});};
 async function wait(condition,label){for(let i=0;i<150;i++){if(await condition())return;await delay(100);}throw Error('Timed out: '+label);}
 async function shot(name){const r=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(out,name+'.png'),Buffer.from(r.data,'base64'));}
 try{
  browser.stderr.on('data',chunk=>{const m=String(chunk).match(/DevTools listening on (ws:\/\/[^\s]+)/);if(m)endpoint=m[1];});
  await wait(()=>endpoint,'Chrome');socket=new WebSocket(endpoint);await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject;});
  send=(method,params={},sessionId=session)=>new Promise((resolve,reject)=>{const id=++sequence;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params,...(sessionId?{sessionId}:{})}));});
  socket.onmessage=event=>{const data=JSON.parse(event.data);if(data.id){const p=pending.get(data.id);if(p){pending.delete(data.id);data.error?p.reject(Error(JSON.stringify(data.error))):p.resolve(data.result);}return;}
   if(data.method==='Network.requestWillBeSent'){const r=data.params.request,u=new URL(r.url);if(u.pathname.startsWith('/api/parent/'))events.push({method:r.method,path:u.pathname});}};
  const target=await send('Target.createTarget',{url:'about:blank'},null);session=(await send('Target.attachToTarget',{targetId:target.targetId,flatten:true},null)).sessionId;
  evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.result.description);return r.result.value;};
  const click=selector=>evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
  const fill=(selector,value)=>evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});e.value=${JSON.stringify(value)};e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));})()`);
  await send('Network.enable');await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});
  stage='email validation';await send('Page.navigate',{url:base+'/?role=parent&mode=account'});
  await wait(()=>evaluate(`document.readyState==='complete'&&!!window.EarlyCareParentOtp&&!!document.querySelector('#parent-form')`),'parent form');
  await fill('#parent-email','invalid');await click('#parent-form button[type="submit"]');
  await wait(()=>evaluate(`!document.querySelector('#email-error').hidden`),'invalid email');
  check(!events.some(r=>r.path.endsWith('/email/request')),'invalid email is rejected before an API call');await shot('01-invalid-email');

  stage='request and wrong code';const requestedAt=Date.now();
  await fill('#parent-email','otp-parent@example.invalid');await click('#parent-form button[type="submit"]');
  await wait(()=>evaluate(`!document.querySelector('#parent-otp-form').hidden`),'OTP step');
  check(events.filter(r=>r.path.endsWith('/email/request')).length===1,'request sent once through Email API');
  check(await evaluate(`document.querySelector('#parent-resend').disabled`),'resend is initially disabled');
  const code=await(await fetch(base+'/fixture-email-code')).text();assert(/^\d{6}$/.test(code),'Synthetic sender captured a code');
  await fill('#parent-otp',code==='000000'?'111111':'000000');await click('#parent-otp-form button[type="submit"]');
  await wait(()=>evaluate(`!document.querySelector('#parent-otp-error').hidden`),'wrong OTP feedback');
  check(await evaluate(`!EarlyCareParentSession.token()&&!document.querySelector('#parent-otp-form').hidden`),'wrong OTP never creates a local session');await shot('02-wrong-otp');
  await fill('#parent-otp',code);await click('#parent-otp-form button[type="submit"]');
  await wait(()=>evaluate(`document.readyState==='complete'&&location.pathname==='/parent-workspace.html'&&!!window.EarlyCareParentWorkspace&&!!document.querySelector('[data-action="bind"]')&&!document.querySelector('[data-action="bind"]').disabled`),'signed-in workspace');
  check(await evaluate(`!!EarlyCareParentSession.token()&&document.querySelector('#child-select').options.length===0`),'verified synthetic Email identity initially has no children');
  await shot('03-unbound-workspace');

  stage='binding';await click('[data-action="bind"]');await wait(()=>evaluate(`!!document.querySelector('#binding-code')`),'binding dialog');await fill('#binding-code','INVALID-SYNTHETIC-INVITATION');await click('#account-bind button[type="submit"]');
  await wait(()=>evaluate(`!document.querySelector('#account-bind .account-error').hidden`),'invalid invitation feedback');
  check(await evaluate(`document.querySelector('#binding-code').value==='INVALID-SYNTHETIC-INVITATION'&&document.querySelector('#child-select').options.length===0`),'invalid invitation preserves input and never invents a child');
  await shot('04-invalid-invitation');
  const invitation=await(await fetch(base+'/fixture-binding-invitation')).json();
  await fill('#binding-code',invitation.invitationCode);await click('#account-bind button[type="submit"]');
  await wait(()=>evaluate(`!document.querySelector('#modal').open&&document.querySelector('#child-select').options.length===1`),'bound child refresh');
  check(await evaluate(`document.querySelector('#child-select').value===${JSON.stringify(invitation.caseId)}`),'successful invitation refresh selects the server-assigned child');
  check(events.filter(r=>r.path==='/api/parent/bindings').length===2,'binding has one explicit invalid and one explicit valid attempt');await shot('05-bound-workspace');

  stage='logout';await click('.workspace-user-toggle');await click('.workspace-logout');
  await wait(()=>evaluate(`location.pathname==='/'&&!!document.querySelector('#parent-form')`),'logout redirect');
  check(await evaluate(`!sessionStorage.getItem('earlycare.parent.accessToken')`),'logout removes the local parent token');await shot('06-logged-out');
  await send('Page.navigate',{url:base+'/parent-workspace.html?mode=account'});
  await wait(()=>evaluate(`!!document.querySelector('#page-content [role="alert"]')`),'protected page after logout');
  check(await evaluate(`document.querySelector('#child-select').options.length===0&&!document.querySelector('[data-parent-task]')`),'signed-out protected page contains no child or task');await shot('07-signed-out-protected');

  stage='relogin cooldown';await send('Page.navigate',{url:base+'/?role=parent&mode=account'});
  await wait(()=>evaluate(`document.readyState==='complete'&&!!document.querySelector('#parent-email')`),'login again');await fill('#parent-email','otp-parent@example.invalid');
  if(Date.now()-requestedAt<60000){await click('#parent-form button[type="submit"]');await wait(()=>evaluate(`!document.querySelector('#email-error').hidden`),'resend cooldown feedback');
   check(await evaluate(`!EarlyCareParentSession.token()`),'cooldown does not fake login');await shot('08-relogin-cooldown');}
  console.log('Waiting only for the synthetic sender resend window; other browser checks can run concurrently.');
  while(Date.now()-requestedAt<61000)await delay(Math.min(1000,61000-(Date.now()-requestedAt)));
  stage='relogin';await click('#parent-form button[type="submit"]');await wait(()=>evaluate(`!document.querySelector('#parent-otp-form').hidden`),'second challenge');
  const nextCode=await(await fetch(base+'/fixture-email-code')).text();assert(/^\d{6}$/.test(nextCode));
  await fill('#parent-otp',nextCode);await click('#parent-otp-form button[type="submit"]');
  await wait(()=>evaluate(`location.pathname==='/parent-workspace.html'&&document.querySelector('#child-select')?.options.length===1`),'relogin bound child');
  check(await evaluate(`document.querySelector('#child-select').value===${JSON.stringify(invitation.caseId)}`),'relogin retains per-child server binding in the same fixture');await shot('09-relogin');
  const report={result:'PASS',checks:pass,evidence,events,artifactDirectory:out,scope:'Actual Chrome and signed-JWT Email/binding HTTP against SQLite; test sender, no real email/MySQL. Consent is pre-recorded in this fixture.'};
  fs.writeFileSync(path.join(out,'result.json'),JSON.stringify(report,null,2));console.log(JSON.stringify({...report,evidence:undefined,events:undefined},null,2));
 }catch(error){if(send&&session)try{await shot('FAIL');}catch{}const report={result:'FAIL',stage,error:error.message,evidence,artifactDirectory:out};fs.writeFileSync(path.join(out,'result.json'),JSON.stringify(report,null,2));console.error(JSON.stringify(report));process.exitCode=1;}
 finally{if(socket)socket.close();browser.kill();}
})().catch(error=>{console.error(error);process.exitCode=1;});
