'use strict';
// Dedicated loopback HTTPS + real synthetic MySQL fixture only. No shared Staging.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),os=require('node:os'),https=require('node:https');
const {spawn}=require('node:child_process');
const temporary=process.env.EARLYCARE_PARENT_BROWSER_EVIDENCE||fs.mkdtempSync(path.join(os.tmpdir(),'earlycare-parent-mvp-browser-'));
fs.mkdirSync(temporary,{recursive:true});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const base=process.env.EARLYCARE_FORMS_BROWSER_BASE||'https://127.0.0.1:5395';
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
 await set(1440,900);await cdp.send('Page.navigate',{url:base+'/parent-mvp-login.html'});await cdp.until("!!document.querySelector('#parent-email:not(:disabled)')");
 check(await cdp.evaluate("!document.querySelector('a[href*=workspace]')"),'login has no unauthenticated workspace shortcut');
 check(await cdp.evaluate("(()=>{const r=document.querySelector('.binding-info-icon').getBoundingClientRect();return r.width===16&&r.height===16&&getComputedStyle(document.querySelector('.binding-info-icon')).fill==='none';})()"),'binding info icon has bounded dimensions and outlined fill');
 for(const [w,h] of [[1440,900],[390,844],[768,1024]]){
   await geometry('login',w,h);
   if(w===1440)check(await cdp.evaluate("document.documentElement.scrollHeight<=900&&document.querySelector('#parent-form .primary-button').getBoundingClientRect().bottom<=900&&document.querySelector('.faq-section').getBoundingClientRect().bottom<=900"),'desktop login and main actions fit 1440x900');
   await click('#parent-open-faq');await geometry('login-help',w,h,'#parent-login-help');await click('#parent-login-help [data-close-login-help]');
 }
 await set(1440,900);
 await fill('#parent-email','parent@example.invalid');await submit('#parent-form');await cdp.until("!document.querySelector('#parent-otp-form').hidden");
 const code=await fixture('/_acceptance/mailbox');check(/^\d{6}$/.test(code),'OTP supplied by synthetic delivery, not fake login');
 await fill('#parent-otp',code==='000000'?'111111':'000000');await submit('#parent-otp-form');await cdp.until("!document.querySelector('#parent-otp-error').hidden");check(true,'wrong OTP displays safe UI error');
 await fill('#parent-otp',code);await submit('#parent-otp-form');await cdp.until("location.pathname==='/parent-mvp-workspace.html'&&!!document.querySelector('[data-action=bind]:not(:disabled)')");check(true,'real OTP HTTP login reaches unbound workspace');
 const invite=JSON.parse(await fixture('/_acceptance/invitation'));
 await click('[data-action=bind]');await cdp.until("!!document.querySelector('#binding-code')");
 await fill('#binding-code',invite.invitationCode);await submit('#account-bind');await cdp.until("!!document.querySelector('.parent-entry-consent[open]')");
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('consent',w,h,'.parent-entry-consent[open]');
 await click('[name=dataUse]');await submit('.parent-entry-consent form');
 await cdp.until("!!document.querySelector('[data-parent-task]')");check(true,'bind and persisted Consent permit tasks with teacher consent left unchecked');
 await click('[data-parent-task]');await cdp.until("!!document.querySelector('.parent-answer-form')");
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('questionnaire',w,h,'#modal');
 await set(1440,900);await fill('[name=respondentName]','合成祖父母');await fill('[name=filledOn]',new Date(Date.now()+8*3600000).toISOString().slice(0,10));await fill('[name=relationship]','GRANDPARENT');await click('[name=answer-0][value=yes]');await click('[data-form-save]');
 await cdp.until("document.querySelector('.parent-form-status')?.textContent.includes('已儲存')||document.querySelector('.parent-form-status')?.textContent.includes('已保存')");check(true,'save draft succeeds against MySQL');
 await cdp.send('Page.reload',{ignoreCache:true});await cdp.until("!!document.querySelector('[data-parent-task]')");await click('[data-parent-task]');await cdp.until("!!document.querySelector('.parent-answer-form')");
 check(await cdp.evaluate("document.querySelector('[name=respondentName]').value==='合成祖父母'&&document.querySelector('[name=relationship]').value==='GRANDPARENT'&&document.querySelector('[name=answer-0][value=yes]').checked"),'reload restores answers, name and relationship from MySQL');
 await submit('.parent-answer-form');await cdp.until("!!document.querySelector('.parent-receipt')");check(true,'submit displays server receipt');
 for(const [w,h] of [[1440,900],[390,844],[768,1024]])await geometry('receipt',w,h,'#modal');
 await cdp.send('Page.reload',{ignoreCache:true});await cdp.until("!!document.querySelector('[data-action=bind]:not(:disabled)')");await click('[data-page=tasks]');await cdp.until("!!document.querySelector('[data-parent-task][data-submitted=true]')");await click('[data-parent-task]');await cdp.until("!!document.querySelector('.parent-receipt')");check(true,'reload obtains persisted completion state and receipt');
 await click('[data-close-definition]');await click('[data-parent-signout]');await cdp.until("location.pathname==='/' && location.search==='?role=parent'");check(await cdp.evaluate("sessionStorage.getItem('earlycare.parent.mvp.accessToken')===null"),'signout removes parent session and returns login');
 check(await cdp.evaluate("document.querySelectorAll('.role-tab').length===3 && document.querySelector('#tab-parent').getAttribute('aria-selected')==='true' && !document.querySelector('#parent-email').disabled"),'signout returns unified three-role login with active parent Email input');
 check(cdp.errors.length===0,'no unhandled browser JavaScript exceptions');
 fs.writeFileSync(path.join(temporary,'results.json'),JSON.stringify({passed,failed:0,evidence,transport:'loopback Kestrel HTTPS with test-only ephemeral certificate exception; independent MySQL; synthetic OTP delivery, no actual mail'},null,2));
 console.log(`RESULT: ${passed} PASS, 0 FAIL; evidence ${temporary}`);
})().catch(async error=>{if(cdp){try{await cdp.screenshot('failure');console.error(await cdp.evaluate('document.body.innerText.slice(-2200)'));}catch{}}console.error(error.stack);process.exitCode=1;}).finally(async()=>{
 if(cdp){try{await cdp.send('Emulation.clearDeviceMetricsOverride');await cdp.send('Browser.close');}catch{}cdp.socket.close();}if(processHandle&&!processHandle.killed)processHandle.kill();
});
