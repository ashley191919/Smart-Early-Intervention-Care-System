'use strict';
// Dedicated loopback HTTPS + real synthetic MySQL fixture only. No shared Staging.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),os=require('node:os'),https=require('node:https');
const {spawn}=require('node:child_process');
const temporary=process.env.EARLYCARE_PARENT_BROWSER_EVIDENCE||fs.mkdtempSync(path.join(os.tmpdir(),'earlycare-parent-mvp-browser-'));
fs.mkdirSync(temporary,{recursive:true});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const base=process.env.EARLYCARE_FORMS_BROWSER_BASE||'https://127.0.0.1:5397';
function fixture(route){if(!route.startsWith('/_acceptance/'))throw Error('fixture only');return new Promise((resolve,reject)=>https.get(base+route,{rejectUnauthorized:false},r=>{let body='';r.setEncoding('utf8');r.on('data',x=>body+=x);r.on('end',()=>r.statusCode===200?resolve(body):reject(Error('fixture HTTP '+r.statusCode)));}).on('error',reject));}
let passed=0;const evidence=[];function check(value,label){assert.ok(value,label);passed++;evidence.push({label,result:'PASS'});}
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
 const browser=process.env.PARENT_TEST_BROWSER||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
 processHandle=spawn(browser,['--headless=new','--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','--disable-extensions','--ignore-certificate-errors','--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+path.join(temporary,'profile'),'about:blank'],{windowsHide:true,stdio:'ignore'});
 let launchError;processHandle.on('error',e=>launchError=e);const active=path.join(temporary,'profile','DevToolsActivePort');
 for(let i=0;i<200&&!fs.existsSync(active);i++){if(launchError)throw launchError;await sleep(50);}if(!fs.existsSync(active))throw Error('browser did not start');
 const port=fs.readFileSync(active,'utf8').split('\n')[0];const target=await(await fetch(`http://127.0.0.1:${port}/json/new?about:blank`,{method:'PUT'})).json();
 const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{socket.addEventListener('open',r,{once:true});socket.addEventListener('error',j,{once:true});});cdp=new CDP(socket);
 await cdp.send('Page.enable');await cdp.send('Runtime.enable');
 const set=async(w,h)=>cdp.send('Emulation.setDeviceMetricsOverride',{width:w,height:h,deviceScaleFactor:1,mobile:false});
 const fill=async(selector,value)=>cdp.evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});e.value=${JSON.stringify(value)};e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));})()`);
 const click=async selector=>cdp.evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
 const submit=async selector=>cdp.evaluate(`document.querySelector(${JSON.stringify(selector)}).requestSubmit()`);
 const geometry=async(label,w,h,dialog)=>{
   await set(w,h);await sleep(150);
   const m=await cdp.evaluate(`(()=>{const main=document.querySelector('.content'),d=document.querySelector(${JSON.stringify(dialog||'dialog[open]')});const r=d?.getBoundingClientRect();return {w:innerWidth,h:innerHeight,dw:document.documentElement.scrollWidth,mw:main?.clientWidth,msw:main?.scrollWidth,dialog:r?{left:r.left,top:r.top,right:r.right,bottom:r.bottom}:null};})()`);
   check(m.w===w&&m.h===h&&m.dw<=w&&(!m.mw||m.msw<=m.mw),label+' no horizontal overflow '+w+'x'+h);
   if(m.dialog)check(m.dialog.left>=-1&&m.dialog.top>=-1&&m.dialog.right<=w+1&&m.dialog.bottom<=h+1,label+' dialog in viewport '+w+'x'+h);
   await cdp.screenshot(label+'-'+w);
 };

 async function reload(){
  const loaded=new Promise((resolve,reject)=>{const timeout=setTimeout(()=>reject(new Error('reload timeout')),10000);const handler=event=>{const m=JSON.parse(event.data);if(m.method==='Page.loadEventFired'){clearTimeout(timeout);cdp.socket.removeEventListener('message',handler);resolve();}};cdp.socket.addEventListener('message',handler);});
  await cdp.send('Page.reload',{ignoreCache:true});await loaded;
 }
 await set(1440,900);await cdp.send('Page.navigate',{url:base+'/?role=parent'});await cdp.until("!!document.querySelector('#parent-email:not(:disabled)')");
 await fill('#parent-email','parent@example.invalid');await submit('#parent-form');await cdp.until("!document.querySelector('#parent-otp-form').hidden");
 const otp=await fixture('/_acceptance/mailbox');await fill('#parent-otp',otp);await submit('#parent-otp-form');
 await cdp.until("location.pathname==='/parent-mvp-workspace.html'&&!!document.querySelector('[data-action=bind]:not(:disabled)')");
 const invite=JSON.parse(await fixture('/_acceptance/invitation'));
 await click('[data-action=bind]');await cdp.until("!!document.querySelector('#binding-code')");await fill('#binding-code',invite.invitationCode);await submit('#account-bind');await cdp.until("!!document.querySelector('.parent-entry-consent[open]')");
 await click('[name=teacher]');
 check(await cdp.evaluate("document.querySelector('.entry-primary').disabled && document.querySelector('[name=dataUse]').required && !document.querySelector('[name=teacher]').required"),'teacher consent alone cannot unlock the required data-use consent');
 await click('[name=teacher]');
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('parent-consent',w,h,'.parent-entry-consent[open]');
 await set(1440,900);
 check(await cdp.evaluate("Array.from(document.querySelectorAll('.entry-actions button:not([hidden])')).every(button=>button.getBoundingClientRect().bottom<=innerHeight)"),'confirm and return-to-login buttons fit the desktop viewport');
 await click('[name=dataUse]');await submit('.parent-entry-consent form');await cdp.until("!!document.querySelector('[data-parent-task]')");
 check(true,'OTP binding and Consent through real HTTPS/MySQL');
 check(await cdp.evaluate("fetch('/api/parent/consent/context',{headers:{Authorization:'Bearer '+sessionStorage.getItem('earlycare.parent.mvp.accessToken')}}).then(r=>r.json()).then(context=>context.targets[0].teacherParticipation==='UNDECIDED')"),'unchecked teacher consent remains undecided on the server');
 const ids=JSON.parse(await fixture('/_acceptance/ids'));
 const tasks=await cdp.evaluate(`fetch('/api/parent/cases/${ids.case}/tasks',{headers:{Authorization:'Bearer '+sessionStorage.getItem('earlycare.parent.mvp.accessToken')}}).then(r=>r.json())`);
 check(tasks.length===4,'parent list shows SNAP Clancy intake satisfaction only');
 check(await cdp.evaluate("document.querySelectorAll('.parent-account-home [data-parent-task]').length===4 && document.querySelectorAll('.stats .stat').length===3 && document.querySelector('.welcome h2').textContent.includes('合成測試孩子')"),'parent home shows the selected child and all four pending tasks');
 check(await cdp.evaluate("!!document.querySelector('[data-action=teacher-invite]:not(:disabled)')"),'teacher invitation action is available for checking consent and assigned tasks');
 check(await cdp.evaluate("Array.from(document.querySelectorAll('.parent-account-home [data-parent-task]')).every(button=>button.getBoundingClientRect().bottom<=innerHeight)"),'four home task actions fit 1440x900');
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('parent-home',w,h);
 await set(1440,900);
 await click('[data-action=review-consent]');await cdp.until("!!document.querySelector('.parent-entry-consent[open]')");
 check(await cdp.evaluate("document.querySelector('[name=dataUse]').checked && !document.querySelector('[name=teacher]').disabled"),'saved consent permits independent teacher participation choice');
 await click('[name=teacher]');await submit('.parent-entry-consent form');await cdp.until("!document.querySelector('.parent-entry-consent[open]')");
 check(await cdp.evaluate("fetch('/api/parent/consent/context',{headers:{Authorization:'Bearer '+sessionStorage.getItem('earlycare.parent.mvp.accessToken')}}).then(r=>r.json()).then(x=>x.targets[0].teacherParticipation==='AGREED')"),'teacher participation change persists in MySQL');
 await click('[data-action=teacher-invite]');await cdp.until("!!document.querySelector('#parent-teacher-code')");
 await cdp.until("document.querySelector('#modal-body img')?.naturalWidth>0");
 check(await cdp.evaluate("document.querySelector('#parent-teacher-code').value.startsWith('T-') && document.querySelector('#modal-body img').src.startsWith('data:image/png;base64,')"),'parent generates real grant code and QR from assigned teacher task');
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('parent-teacher-invitation',w,h,'#modal[open]');
 await set(1440,900);
 const parentTeacherUrl=await cdp.evaluate("document.querySelector('#modal-body a[target=_blank]').href");
 await cdp.send('Page.navigate',{url:parentTeacherUrl});await cdp.until("document.querySelector('#teacher-code')?.value.startsWith('T-')");
 await submit('#teacher-form');await cdp.until("location.pathname==='/teacher-workspace.html' && location.search.includes('parent-authorized') && document.querySelector('.content')?.hidden===false");
 check(true,'parent-issued invitation verifies through teacher login and opens assigned workspace');
 await geometry('parent-authorized-teacher-home',1440,900);
 await cdp.send('Page.navigate',{url:base+'/parent-mvp-workspace.html'});await cdp.until("!!document.querySelector('[data-parent-task]')");
 await click('[data-page=help]');await cdp.until("document.querySelector('#page-content .article')?.textContent.includes('綁定孩子')");check(true,'parent help opens from the sidebar');
 await click('.parent-identity-menu summary');
 check(await cdp.evaluate("document.querySelector('.parent-identity-menu').open && document.querySelector('[data-parent-signout]').getBoundingClientRect().bottom<=innerHeight"),'parent identity menu reveals signout');
 await click('.parent-identity-menu summary');
 await click('[data-page=tasks]');
 async function fillStructured(){
  await fill('[name=respondentName]','合成填表人');await fill('[name=filledOn]','2026-12-01');
  await cdp.evaluate("(()=>{const f=document.querySelector('#answer-form');f.elements.relationship.value='MOTHER';const gate=Array.from(f.querySelectorAll('[data-field]')).find(x=>x.querySelector('legend').textContent.includes('是否於本院接受療育'));if(gate)gate.querySelector('input[value=\"2\"]').checked=true;for(const e of f.querySelectorAll('input[required]')){if(e.type==='radio'){if(!f.querySelector('input[name=\"'+e.name+'\"]:checked'))e.checked=true;}else if(e.type==='date')e.value='2026-12-01';else if(!e.value)e.value='合成兒童';}f.querySelectorAll('textarea').forEach(e=>e.value='合成補充觀察');const choices=f.querySelectorAll('input[type=checkbox]');if(choices[0])choices[0].checked=true;const n=f.querySelector('input[type=number]');if(n)n.value='2';f.dispatchEvent(new Event('input',{bubbles:true}));})()");
 }
 for(const title of ['早療評估個案基本資料','滿意度']){
  const task=tasks.find(t=>t.questionnaireTitle.includes(title));assert(task);
  const taskButton=`[data-parent-task="${task.taskId}"]`;
  await cdp.until(`!!document.querySelector(${JSON.stringify(taskButton)})`);
  await click(taskButton);
  await cdp.until(`location.pathname==='/structured-questionnaire.html'&&new URLSearchParams(location.search).get('taskId')===${JSON.stringify(task.taskId)}&&document.querySelector('#answer-form')?.hidden===false`);
  check(true,'parent task list opens the assigned form '+title);
  await fillStructured();check(await cdp.evaluate("document.querySelector('#answer-form').checkValidity()"),'parent structured form valid '+title);
  await click('#back');
  await cdp.until("document.querySelector('#unsaved-questionnaire').open");
  check(await cdp.evaluate("location.pathname==='/structured-questionnaire.html'&&document.querySelector('[name=respondentName]').value==='合成填表人'"),'dirty parent navigation keeps answers '+title);
  await click('#unsaved-continue');
  await click('#back');
  await click('#unsaved-save');
  await cdp.until("!document.querySelector('#unsaved-questionnaire').open&&document.querySelector('#status').textContent.startsWith('上次保存')");
  check(true,'parent typed draft saves from leave dialog '+title);
  await reload();await cdp.until("document.querySelector('[name=respondentName]').value==='合成填表人'");check(await cdp.evaluate("Array.from(document.querySelectorAll('textarea')).every(e=>e.value==='合成補充觀察')"),'typed drafts restored '+title);
  await cdp.evaluate('window.confirm=()=>true');await submit('#answer-form');await cdp.until("!document.querySelector('#completed').hidden");check(true,'parent submit server receipt '+title);
  for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('live-'+task.questionnaireId,w,h);
  await set(1440,900);
  await reload();await cdp.until("!document.querySelector('#completed').hidden");check(true,'parent refresh reads receipt '+title);
  await click('#complete-back');
  await cdp.until("location.pathname==='/parent-mvp-workspace.html'&&!!document.querySelector('[data-page=tasks]')");
  await click('[data-page=tasks]');
  const completedTaskButton=taskButton+'[data-submitted="true"]';
  await cdp.until(`!!document.querySelector(${JSON.stringify(completedTaskButton)})`);
  await click(completedTaskButton);
  await cdp.until("location.pathname==='/structured-questionnaire.html'&&document.querySelector('#completed')?.hidden===false");
  check(true,'parent task list reopens the submitted receipt '+title);
  await click('#complete-back');
  await cdp.until("location.pathname==='/parent-mvp-workspace.html'&&!!document.querySelector('[data-page=tasks]')");
  await click('[data-page=tasks]');
 }
 const invitation=JSON.parse(await fixture('/_acceptance/school-invitation'));
 await cdp.send('Page.navigate',{url:base+'/?role=teacher#code='+encodeURIComponent(invitation.authorizationCode)});await cdp.until("document.querySelector('#teacher-code').value.length>0");await submit('#teacher-form');
 await cdp.until("location.pathname==='/teacher-workspace.html'&&!!document.querySelector('[data-form]')");await click('[data-form]');await cdp.until("location.pathname==='/structured-questionnaire.html'&&!document.querySelector('#answer-form').hidden");
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('teacher-questionnaire-shell',w,h);
 await set(1440,900);
 check(await cdp.evaluate("document.querySelector('#identity-role').textContent==='幼兒園教師' && document.querySelectorAll('.workspace-nav a:not([hidden])').length===3 && !document.querySelector('#source')"),'teacher questionnaire matches workspace navigation without internal source text');
 check(await cdp.evaluate("document.querySelectorAll('[data-field]').length===63&&document.querySelector('#relationship-label').hidden"),'teacher scoped 63 field school form');
 await fillStructured();
 await click('#back');await cdp.until("document.querySelector('#unsaved-questionnaire').open");
 check(await cdp.evaluate("location.pathname==='/structured-questionnaire.html'&&document.querySelector('[name=respondentName]').value==='合成填表人'"),'dirty teacher navigation keeps answers');
 await click('#unsaved-save');
 await cdp.until("!document.querySelector('#unsaved-questionnaire').open&&document.querySelector('#status').textContent.startsWith('上次保存')");
 check(true,'teacher saves from the leave dialog');
 await click('[data-workspace-page="tasks"]');
 const teacherTasksActive="document.querySelector('#tasks-page')?.hidden===false&&document.querySelector('#home-page')?.hidden===true&&document.querySelector('[data-nav=tasks]')?.getAttribute('aria-current')==='page'&&!!document.querySelector('#teacher-questionnaire-list [data-form]')";
 await cdp.until(teacherTasksActive);
 check(await cdp.evaluate("document.activeElement.id==='tasks-title'"),'teacher form link opens the assigned task list directly');
 await cdp.until("document.querySelector('#teacher-questionnaire-list [data-form]')?.textContent==='繼續填寫'");
 check(true,'teacher task list shows the persisted draft');
 await geometry('teacher-task-list-desktop',1440,900);
 await geometry('teacher-task-list-mobile',390,844);
 await set(1440,900);
 await click('[data-nav="home"]');
 await cdp.until("document.querySelector('#home-page')?.hidden===false");
 await click('[data-nav="tasks"]');
 await cdp.until(teacherTasksActive);
 check(true,'teacher sidebar switches from the homepage to the task list');
 await click('#teacher-questionnaire-list [data-form]');
 await cdp.until("location.pathname==='/structured-questionnaire.html'&&!document.querySelector('#answer-form').hidden");
 await reload();await cdp.until("document.querySelector('[name=respondentName]').value==='合成填表人'");check(await cdp.evaluate("Array.from(document.querySelectorAll('textarea')).every(e=>e.value==='合成補充觀察')"),'teacher school comments persist');
 await cdp.evaluate('window.confirm=()=>true');await submit('#answer-form');await cdp.until("!document.querySelector('#completed').hidden");check(true,'teacher school submit commits real MySQL');
 await reload();await cdp.until("!document.querySelector('#completed').hidden");check(true,'teacher refresh reads receipt after grant used');
 check(cdp.errors.length===0,'no unhandled browser exceptions');
 fs.writeFileSync(path.join(temporary,'results.json'),JSON.stringify({passed,failed:0,evidence,transport:'loopback Kestrel HTTPS with test-only ephemeral certificate exception; independent MySQL; synthetic OTP delivery, no actual mail'},null,2));
 console.log(`RESULT: ${passed} PASS, 0 FAIL; evidence ${temporary}`);
})().catch(async error=>{if(cdp){try{await cdp.screenshot('failure');console.error(await cdp.evaluate('JSON.stringify({status:document.querySelector("#status")?.textContent,error:document.querySelector("#error")?.textContent,valid:document.querySelector("#answer-form")?.checkValidity(),invalid:Array.from(document.querySelectorAll(":invalid")).map(x=>[x.name,x.validationMessage])})')); }catch{}}console.error(error.stack);process.exitCode=1;}).finally(async()=>{
 if(cdp){try{await cdp.send('Emulation.clearDeviceMetricsOverride');await cdp.send('Browser.close');}catch{}cdp.socket.close();}if(processHandle&&!processHandle.killed)processHandle.kill();
});
