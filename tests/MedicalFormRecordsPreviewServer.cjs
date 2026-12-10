'use strict';
// HTTPS, loopback-only synthetic consumer fixture. No API Host, DB, login or persistence.
const https=require('node:https'),fs=require('node:fs'),fixture=require('./MedicalFormRecordsFixture.cjs');
async function createRecordsPreviewServer(tls){
 const routes=[];const page={on(){},route:async(pattern,handle)=>routes.push({pattern,handle})};
 const browser={newContext:async()=>({newPage:async()=>page})};
 await fixture.setup(browser,{width:1440,height:900},fixture.all,{mixed:true});
 return https.createServer(tls,async(req,res)=>{
  const u=new URL(req.url,fixture.origin);let raw='';for await(const part of req)raw+=part;let body=null;try{body=raw?JSON.parse(raw):null;}catch{res.writeHead(400);res.end();return;}
  if(u.pathname.endsWith('/export.xlsx')){res.writeHead(503,{'Content-Type':'application/json'});res.end(JSON.stringify({code:'SYNTHETIC_PREVIEW_NO_WORKBOOK'}));return;}
  const match=routes.slice().reverse().find(r=>r.pattern==='**/*'||r.pattern==='**/api/auth/me'&&u.pathname==='/api/auth/me'||r.pattern==='**/export.xlsx'&&u.pathname.endsWith('/export.xlsx'));
  const request={url:()=>u.href,method:()=>req.method,postDataJSON:()=>body,headers:()=>req.headers};
  try{await match.handle({request:()=>request,abort:()=>{res.writeHead(404);res.end();},fulfill:async r=>{res.writeHead(r.status||200,{'Cache-Control':'no-store',...(r.contentType?{'Content-Type':r.contentType}:{}),...r.headers});res.end(r.body);}});}catch{if(!res.headersSent)res.writeHead(500);res.end();}
 });
}
module.exports={createRecordsPreviewServer};
if(require.main===module){const [key,cert]=process.argv.slice(2);if(!key||!cert)throw Error('Provide loopback TLS key/cert paths');createRecordsPreviewServer({key:fs.readFileSync(key),cert:fs.readFileSync(cert)}).then(server=>{server.listen(0,'127.0.0.1',()=>{console.log('SYNTHETIC ONLY: no real identity, saving, results, Excel or database');console.log('https://127.0.0.1:'+server.address().port+'/case-detail.html?source=api&caseId=20000000-0000-4000-8000-000000000001&tab=forms');});});}
