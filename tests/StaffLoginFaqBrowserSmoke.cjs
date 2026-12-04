"use strict";
// Isolated browser acceptance only. No shared backend, credentials or database.
const assert=require('node:assert/strict'), fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {spawn}=require('node:child_process');
const temporary=fs.mkdtempSync(path.join(os.tmpdir(),'staff-faq-browser-'));
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const server=require('./StaffLoginEntryPreviewServer.cjs').createPreviewServer();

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
 await new Promise(r=>server.listen(0,'127.0.0.1',r));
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



 const origin='http://127.0.0.1:'+server.address().port;
 const reports=[];
 for(const [width,height] of [[1440,900],[390,844]]) {
  await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});
  await cdp.send('Page.navigate',{url:origin+'/staff-login.html'});
  await cdp.until("document.readyState === 'complete' && !!document.querySelector('#open-staff-faq')");
  await cdp.evaluate("document.querySelector('#staff-account').value='synthetic';document.querySelector('#open-staff-faq').focus()");
  await cdp.send('Input.dispatchKeyEvent',{type:'keyDown',key:'Enter',code:'Enter',windowsVirtualKeyCode:13,text:'\r',unmodifiedText:'\r'});
  await cdp.send('Input.dispatchKeyEvent',{type:'keyUp',key:'Enter',code:'Enter',windowsVirtualKeyCode:13});
  await cdp.until("document.querySelector('#staff-faq-dialog').open");
  assert.equal(await cdp.evaluate("document.activeElement.id"),'close-staff-faq');
  const report=await cdp.evaluate(`(()=>{const d=document.documentElement,q=document.querySelector('#staff-faq-dialog'),r=q.getBoundingClientRect(),b=document.querySelector('.login-button').getBoundingClientRect();return {width:innerWidth,height:innerHeight,documentWidth:d.scrollWidth,documentHeight:d.scrollHeight,dialog:{left:r.left,right:r.right,top:r.top,bottom:r.bottom},clientHeight:q.clientHeight,scrollHeight:q.scrollHeight,questions:[...q.querySelectorAll('h3')].map(x=>x.textContent),loginButton:{top:b.top,bottom:b.bottom}}})()`);
  assert(report.documentWidth<=width);assert(report.dialog.left>=0&&report.dialog.right<=width);
  assert(report.dialog.top>=0&&report.dialog.bottom<=height+1);assert.equal(report.questions.length,6);
  // Modal must retain focus even when Tab wraps past its last button.
  await cdp.evaluate("document.querySelector('#staff-faq-done').focus()");
  await cdp.send('Input.dispatchKeyEvent',{type:'keyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
  await cdp.send('Input.dispatchKeyEvent',{type:'keyUp',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
  assert(await cdp.evaluate("document.querySelector('#staff-faq-dialog').contains(document.activeElement)"));
  assert.equal(await cdp.evaluate('document.activeElement.id'),'close-staff-faq');
  await cdp.send('Input.dispatchKeyEvent',{type:'keyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9,modifiers:8});
  await cdp.send('Input.dispatchKeyEvent',{type:'keyUp',key:'Tab',code:'Tab',windowsVirtualKeyCode:9,modifiers:8});
  assert.equal(await cdp.evaluate('document.activeElement.id'),'staff-faq-done');
  const done=await cdp.evaluate("document.querySelector('#staff-faq-done').scrollIntoView({block:'nearest'});(()=>{const r=document.querySelector('#staff-faq-done').getBoundingClientRect();return {top:r.top,bottom:r.bottom}})()");
  assert(done.top>=0&&done.bottom<=height);
  report.done=done;
  await cdp.screenshot('faq-bottom-'+width);
  await cdp.evaluate("document.querySelector('#close-staff-faq').focus()");
  await cdp.screenshot('faq-'+width);
  await cdp.send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
  await cdp.send('Input.dispatchKeyEvent',{type:'keyUp',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
  await cdp.until("!document.querySelector('#staff-faq-dialog').open");
  assert.equal(await cdp.evaluate('document.activeElement.id'),'open-staff-faq');
  for(const close of ['close-staff-faq','staff-faq-done']) {
   await cdp.evaluate("document.querySelector('#open-staff-faq').click()");
   await cdp.evaluate("document.querySelector('#"+close+"').click()");
   assert.equal(await cdp.evaluate('document.activeElement.id'),'open-staff-faq');
  }
  assert.equal(await cdp.evaluate("document.querySelector('#staff-account').value"),'synthetic');
  await cdp.screenshot('login-'+width);reports.push(report);
 }
 assert.deepEqual(cdp.errors,[]);
 fs.writeFileSync(path.join(temporary,'results.json'),JSON.stringify(reports,null,2));
 console.log('PASS: FAQ keyboard/open/close/Escape/focus/input preservation; '+JSON.stringify(reports)+'; artifacts '+temporary);
})().catch(e=>{console.error(e);process.exitCode=1;}).finally(async()=>{
 if(cdp){await cdp.send('Emulation.clearDeviceMetricsOverride').catch(()=>{});cdp.socket.close();}
 if(processHandle)processHandle.kill();server.closeAllConnections();await new Promise(r=>server.close(r));
});
