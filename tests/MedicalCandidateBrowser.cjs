"use strict";
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),http=require('node:http');
const {spawn}=require('node:child_process');
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
let temporary;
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

module.exports=async function runCandidate({page='case-detail.html',bootstrap,api,run}) {
 temporary=fs.mkdtempSync(path.join(os.tmpdir(),'medical-candidate-browser-'));
 const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot');
 const staticServer=require('./StaffLoginEntryPreviewServer.cjs').createPreviewServer();
 const server=http.createServer(async(req,res)=>{
  try {const url=new URL(req.url,'http://127.0.0.1');
   if(url.pathname.startsWith('/api/')) return await api(req,res,url);
   if(url.pathname==='/'+page){
    let html=fs.readFileSync(path.join(root,page),'utf8');
    // Test-only host removes page-owned Demo/auth handlers; production files remain intact.
    html=html.replace(/<script\b[^>]*src=["'][^"']+["'][^>]*>\s*<\/script>/gi,'');
    html=html.replace('</body>',`<script>${bootstrap}</script></body>`);
    res.writeHead(200,{'Content-Type':'text/html; charset=utf-8','Cache-Control':'no-store'});res.end(html);return;
   }
   staticServer.emit('request',req,res);
  }catch {res.writeHead(500);res.end('Isolated fixture failed');}
 });
 let processHandle,cdp;
 try {
  await new Promise(r=>server.listen(0,'127.0.0.1',r));
  const origin='http://127.0.0.1:'+server.address().port;
  const edge=process.env.MEDICAL_TEST_BROWSER||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
  processHandle=spawn(edge,['--headless=new','--no-first-run','--no-default-browser-check','--disable-background-networking','--disable-sync','--disable-extensions','--remote-debugging-port=0','--remote-debugging-address=127.0.0.1','--user-data-dir='+path.join(temporary,'profile'),'about:blank'],{windowsHide:true,stdio:'ignore'});
  let launchError;processHandle.on('error',e=>launchError=e);
  const active=path.join(temporary,'profile','DevToolsActivePort');
  for(let i=0;i<200&&!fs.existsSync(active);i++){if(launchError)throw launchError;await sleep(50);}
  if(!fs.existsSync(active))throw Error('Browser launch timeout');
  const port=fs.readFileSync(active,'utf8').split('\n')[0];
  const target=await(await fetch(`http://127.0.0.1:${port}/json/new?about:blank`,{method:'PUT'})).json();
  const socket=new WebSocket(target.webSocketDebuggerUrl);await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
  cdp=new CDP(socket);await cdp.send('Page.enable');await cdp.send('Runtime.enable');
  await run({cdp,origin,temporary});
  if(cdp.errors.length)throw Error(cdp.errors.join('\n'));
  console.log('PASS: isolated real-page browser; artifacts '+temporary);
 } finally {
  if(cdp){await cdp.send('Emulation.clearDeviceMetricsOverride').catch(()=>{});cdp.socket.close();}
  processHandle?.kill();server.closeAllConnections();await new Promise(r=>server.close(r));staticServer.close();
 }
};
