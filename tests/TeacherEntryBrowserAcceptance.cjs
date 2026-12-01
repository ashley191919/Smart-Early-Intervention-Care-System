// Real browser against isolated static files + explicit denial fixtures. No MySQL or real teacher session.
'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),os=require('node:os'),http=require('node:http');
const {spawn}=require('node:child_process');const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const temporary=fs.mkdtempSync(path.join(os.tmpdir(),'earlycare-teacher-entry-'));const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot');
let apiRequests=0,passed=0;function check(value,label){assert.ok(value,label);passed++;}
const server=http.createServer((req,res)=>{const url=new URL(req.url,'http://localhost');if(url.pathname.startsWith('/api/')){apiRequests++;res.writeHead(401,{'Content-Type':'application/json','Cache-Control':'no-store'});res.end(JSON.stringify({code:'SESSION_REQUIRED'}));return;}
 const file=path.resolve(root,'.'+decodeURIComponent(url.pathname==='/'?'/index.html':url.pathname));if(!file.startsWith(root+path.sep)||!fs.existsSync(file)||!fs.statSync(file).isFile()){res.writeHead(404);res.end();return;}
 const mime={'.html':'text/html; charset=utf-8','.js':'text/javascript; charset=utf-8','.css':'text/css; charset=utf-8','.png':'image/png'};res.writeHead(200,{'Content-Type':mime[path.extname(file)]||'application/octet-stream','Cache-Control':'no-store'});res.end(fs.readFileSync(file));});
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
 await new Promise(r=>server.listen(0,'127.0.0.1',r));const base='http://127.0.0.1:'+server.address().port;
 processHandle=spawn(process.env.PARENT_TEST_BROWSER||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',['--headless=new','--no-first-run','--disable-background-networking','--disable-sync','--disable-extensions','--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+path.join(temporary,'profile'),'about:blank'],{windowsHide:true,stdio:'ignore'});
 const active=path.join(temporary,'profile','DevToolsActivePort');for(let i=0;i<200&&!fs.existsSync(active);i++)await sleep(50);assert.ok(fs.existsSync(active));
 const port=fs.readFileSync(active,'utf8').split('\n')[0];const target=await(await fetch(`http://127.0.0.1:${port}/json/new?about:blank`,{method:'PUT'})).json();const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise(r=>socket.addEventListener('open',r,{once:true}));cdp=new CDP(socket);await cdp.send('Page.enable');await cdp.send('Runtime.enable');
 await cdp.send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});
 await cdp.send('Page.navigate',{url:base+'/'});await cdp.until("!!document.querySelector('#parent-email')");
 for(const [width,height] of [[1440,900],[390,844],[768,1024]]){
  await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
  check(await cdp.evaluate(`document.documentElement.scrollWidth<=${width}&&Array.from(document.querySelectorAll('.role-tab')).every(x=>x.getBoundingClientRect().width>50)`),'three role tabs fit '+width);
  check(await cdp.evaluate("!!document.querySelector('#parent-email')&&!document.querySelector('#parent-phone')&&!document.querySelector('#panel-parent a[href*=workspace]')"),'Email-only parent entry '+width);
  await cdp.screenshot('unified-parent-'+width);
 }
 await cdp.send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});
 await cdp.evaluate("document.querySelector('#tab-medical').click()");await cdp.until("location.pathname==='/staff-login.html'");
 check(await cdp.evaluate("!!document.querySelector('#organization-code')&&!!document.querySelector('#staff-password')"),'medical entry reaches organization Cookie login');await cdp.screenshot('unified-staff-1440');
 await cdp.send('Page.navigate',{url:base+'/?role=teacher'});await cdp.until("document.querySelector('#tab-teacher')?.getAttribute('aria-selected')==='true'");
 check(await cdp.evaluate("!document.querySelector('#panel-teacher a[href*=teacher-workspace]')"),'teacher has no pre-auth shortcut');
 check(await cdp.evaluate("!!document.querySelector('#teacher-code')&&!!document.querySelector('#scan-qr')"),'authorization-code and QR entry retained');
 check(await cdp.evaluate("document.documentElement.scrollWidth<=1440&&document.querySelector('#teacher-form button[type=submit]').getBoundingClientRect().bottom<=900"),'teacher login actions fit desktop');await cdp.screenshot('teacher-login-1440');
 await cdp.evaluate("document.querySelector('#scan-qr').click()");await cdp.until("!document.querySelector('#teacher-scan').hidden");check(true,'QR entry still opens scan flow');
 for(const query of ['', '?mode=authorized']){
  const previous=apiRequests;await cdp.send('Page.navigate',{url:base+'/teacher-workspace.html'+query});await cdp.until("document.querySelector('.content')?.textContent.includes('無法取得填答任務')");
  check(apiRequests>previous,'direct URL checks backend session '+query);check(await cdp.evaluate("document.querySelectorAll('[data-form],#questions input').length===0"),'unauthorized URL has no assigned questionnaire '+query);
  check(await cdp.evaluate("document.querySelector('#nav-count').textContent==='—'"),'unverified view does not report fixture task count '+query);
  check(await cdp.evaluate("document.querySelectorAll('.content [data-nav]:not(:disabled)').length===0&&!!document.querySelector('.content a[href=\"/?role=teacher\"]')"),'denied view offers teacher login '+query);
 }
 await cdp.screenshot('teacher-denied-1440');check(cdp.errors.length===0,'no unhandled JavaScript errors');console.log(`RESULT: ${passed} PASS, 0 FAIL; static denial fixtures, no real teacher authentication. Screenshots: ${temporary}`);
})().catch(async e=>{if(cdp){try{await cdp.screenshot('failure');}catch{}}console.error(e.stack);process.exitCode=1;}).finally(async()=>{if(cdp){try{await cdp.send('Emulation.clearDeviceMetricsOverride');await cdp.send('Browser.close');}catch{}cdp.socket.close();}if(processHandle&&!processHandle.killed)processHandle.kill();server.close();});
