// Real browser against isolated static files + explicit denial fixtures. No MySQL or real teacher session.
'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),os=require('node:os'),http=require('node:http');
const {spawn}=require('node:child_process');const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const temporary=fs.mkdtempSync(path.join(os.tmpdir(),'earlycare-structured-forms-'));const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot');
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

 const catalog=JSON.parse(fs.readFileSync(path.join(root,'forms/catalog.json'),'utf8'));
 await cdp.send('Page.navigate',{url:base+'/questionnaire-library.html'});await cdp.until("document.querySelectorAll('#form-list a').length===5");check(true,'five forms listed');
 for(const code of ['FJUH_INTAKE','FJUH_SATISFACTION','FJUH_SCHOOL']){
  const item=catalog.find(x=>x.code===code);const def=JSON.parse(fs.readFileSync(path.join(root,'forms',item.file),'utf8'));
  await cdp.send('Page.navigate',{url:base+'/structured-questionnaire.html?'+new URLSearchParams({template:code,role:item.role==='TEACHER'?'teacher':'parent'})});
  await cdp.until("document.querySelector('#answer-form')?.hidden===false");
  check(await cdp.evaluate(`document.querySelectorAll('[data-field]').length===${item.questionCount}`),'all source fields rendered '+code);
  check(await cdp.evaluate("document.querySelector('#save').hidden&&document.querySelector('#reload').hidden&&document.querySelector('#submit').textContent==='檢查內容'"),'blank templates never claim server save '+code);
  check(await cdp.evaluate("document.querySelector('#back').pathname==='/questionnaire-library.html'&&document.querySelector('#signout').closest('details').hidden"),'blank forms link back to the library without session controls '+code);
  if(code==='FJUH_SATISFACTION'){
   await cdp.evaluate("(()=>{const box=Array.from(document.querySelectorAll('[data-field]')).find(x=>x.querySelector('legend').textContent.includes('是否於本院接受療育'));box.querySelector('input[value=\"2\"]').click();})()");
   check(await cdp.evaluate("document.querySelectorAll('[data-field][hidden]').length===14"),'14 therapy ratings skipped for no local therapy');
   await cdp.evaluate("(()=>{const box=Array.from(document.querySelectorAll('[data-field]')).find(x=>x.querySelector('legend').textContent.includes('是否於本院接受療育'));box.querySelector('input[value=\"1\"]').click();})()");
   check(await cdp.evaluate("document.querySelectorAll('[data-field][hidden]').length===0"),'local therapy reveals required ratings');
  }
  if(code==='FJUH_SCHOOL')check(await cdp.evaluate("document.querySelectorAll('#fields textarea').length===3&&document.querySelectorAll('.form-section').length===3"),'three school scopes and independent comments');
  await cdp.evaluate("(()=>{const f=document.querySelector('#answer-form');f.elements.respondentName.value='合成填表人';f.elements.filledOn.value='2026-12-01';f.elements.relationship.value='MOTHER';for(const e of f.querySelectorAll('input[required]')){if(e.type==='radio'){if(!f.querySelector('input[name=\"'+e.name+'\"]:checked'))e.checked=true;}else if(e.type==='date')e.value='2026-12-01';else if(!e.value)e.value='合成內容';}f.dispatchEvent(new Event('input',{bubbles:true}));})()");
  check(await cdp.evaluate("document.querySelector('#answer-form').checkValidity()"),'complete active required fields '+code);
  await cdp.evaluate("document.querySelector('#answer-form').requestSubmit()");await cdp.until("document.querySelector('#status').textContent==='內容檢查完成。'");check(true,'content check completes without pretending submission '+code);
  for(const [width,height] of [[1440,900],[390,844],[768,1024]]){
   await cdp.send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
   check(await cdp.evaluate(`document.documentElement.scrollWidth<=${width}`),'no overflow '+code+' '+width);
   if(width===1440)await cdp.evaluate("document.querySelector('.content').scrollTop=0");else await cdp.evaluate('scrollTo(0,0)');
   await cdp.screenshot(code+'-'+width);
  }
  await cdp.send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});
 }
 check(apiRequests===0,'blank source forms call no patient or save endpoints');
 check(cdp.errors.length===0,'no browser JavaScript errors');
 console.log(`RESULT: ${passed} PASS, 0 FAIL; source-form browser checks only, no real login or persistence. Screenshots: ${temporary}`);
})().catch(async e=>{if(cdp){try{await cdp.screenshot('failure');}catch{}}console.error(e.stack);process.exitCode=1;}).finally(async()=>{if(cdp){try{await cdp.send('Emulation.clearDeviceMetricsOverride');await cdp.send('Browser.close');}catch{}cdp.socket.close();}if(processHandle&&!processHandle.killed)processHandle.kill();server.close();});
