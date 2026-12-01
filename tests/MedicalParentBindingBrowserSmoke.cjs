"use strict";
// Isolated browser acceptance only. No shared backend, credentials or database.
const assert=require('node:assert/strict'), fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {spawn}=require('node:child_process');
const temporary=fs.mkdtempSync(path.join(os.tmpdir(),'medical-binding-browser-'));
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const server=require('./MedicalRolePreviewServer.cjs').createRolePreviewServer();
const {records}=require('./MedicalCaseFixtures.cjs');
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
 const requests=[];
 await cdp.send('Network.enable');
 cdp.socket.addEventListener('message',e=>{const m=JSON.parse(e.data);if(m.method==='Network.requestWillBeSent')requests.push(m.params.request);});
 for(const source of ['demo','empty','api','api-empty']) for(const [width,height] of [[1440,900],[390,844]]){
   await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<500});
   const url=origin+'/'+(source.includes('empty')?'case-detail-empty.html':'case-detail.html')+'?'+(source.startsWith('api')?'source=api&caseId='+records[0].caseId:'previewActor=manager');
   await cdp.send('Page.navigate',{url});
   await cdp.until("!!document.querySelector('.parent-binding-panel') && !document.querySelector('[data-staff-protected]').hidden");
   const data=await cdp.evaluate(`(()=>{
     const card=document.querySelector('.parent-binding-panel'), main=document.querySelector('main'), d=document.documentElement;
     const buttons=[...card.querySelectorAll('button')];
     buttons.forEach(b=>b.click());card.scrollIntoView({block:'nearest',behavior:'instant'});
     const r=card.getBoundingClientRect();
     return {width:innerWidth,height:innerHeight,documentWidth:d.scrollWidth,documentHeight:d.scrollHeight,
       mainHeight:main.clientHeight,mainScrollHeight:main.scrollHeight,
       card:{left:r.left,right:r.right,top:r.top,bottom:r.bottom},
       titles:[...document.querySelectorAll('.detail-basic-grid h2')].map(e=>e.textContent),
       disabled:buttons.every(b=>b.disabled),text:card.textContent,nav:document.querySelector('.main-nav').textContent};
   })()`);
   console.log(source+'-'+width+': '+JSON.stringify(data));
   assert(data.documentWidth<=width);assert(data.disabled);assert(data.text.includes('目前無法產生或複製邀請碼。'));
   assert.deepEqual(data.titles,['兒童基本資料','家長／主要聯絡人']);assert(data.nav.includes('總覽'));
   assert(data.card.left>=0&&data.card.right<=width&&data.card.top>=0&&data.card.bottom<=height+1);
   await cdp.screenshot(source+'-'+width);
   await cdp.evaluate("document.querySelectorAll('[role=tab]')[1].click()");
   assert.equal(await cdp.evaluate("document.querySelector('.parent-binding-panel').closest('[role=tabpanel]').hidden"),true);
   await cdp.evaluate("document.querySelectorAll('[role=tab]')[0].click()");
 }
 assert.equal(requests.some(r=>/invit|binding/i.test(new URL(r.url).pathname)&&new URL(r.url).pathname.startsWith('/api/')),false);
 assert.deepEqual(cdp.errors,[]);
 console.log('PASS: real page, both sources, disabled operations, tabs, RWD; artifacts '+temporary);
})().catch(e=>{console.error(e);process.exitCode=1;}).finally(async()=>{
 if(cdp){await cdp.send('Emulation.clearDeviceMetricsOverride').catch(()=>{});cdp.socket.close();}
 if(processHandle)processHandle.kill();server.closeAllConnections();await new Promise(r=>server.close(r));
});
