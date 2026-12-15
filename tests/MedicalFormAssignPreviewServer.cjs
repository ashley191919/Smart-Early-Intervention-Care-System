'use strict';
// Loopback-only consumer preview. Synthetic memory only; no backend proxy or database.
const https=require('node:https'),fs=require('node:fs'),f=require('./MedicalFormAssignFixture.cjs');
async function createFormAssignPreviewServer(tls,options={}){
 const routes=[],page={on(){},route:async(pattern,handle)=>routes.push({pattern,handle})},browser={newContext:async()=>({newPage:async()=>page})};await f.setup(browser,{width:1440,height:900},f.all,options);
 return https.createServer(tls,async(req,res)=>{
  const u=new URL(req.url,f.origin);let raw='';for await(const chunk of req)raw+=chunk;let body;try{body=raw?JSON.parse(raw):null;}catch{res.writeHead(400);res.end();return;}
  const matches=routes.slice().reverse().filter(r=>r.pattern==='**/*'||r.pattern==='**/api/auth/me'&&u.pathname==='/api/auth/me'||r.pattern==='**/questionnaire-versions'&&u.pathname.endsWith('/questionnaire-versions')||r.pattern==='**/tasks/batch'&&u.pathname.endsWith('/tasks/batch')||r.pattern==='**/tasks'&&u.pathname.endsWith('/tasks'));
  const request={url:()=>u.href,method:()=>req.method,postDataJSON:()=>body,headers:()=>req.headers};let index=0;
  const next=async()=>{const match=matches[index++];if(!match){res.writeHead(404);res.end();return;}await match.handle({request:()=>request,fallback:next,abort:()=>{res.writeHead(404);res.end();},fulfill:async r=>{res.writeHead(r.status||200,{'Cache-Control':'no-store',...(r.contentType?{'Content-Type':r.contentType}:{}),...r.headers});res.end(r.body);}});};
  try{await next();}catch{if(!res.headersSent)res.writeHead(500);res.end();}
 });
}
module.exports={createFormAssignPreviewServer};
if(require.main===module){const [key,cert]=process.argv.slice(2);if(!key||!cert)throw Error('Provide loopback TLS key/cert paths');createFormAssignPreviewServer({key:fs.readFileSync(key),cert:fs.readFileSync(cert)}).then(s=>s.listen(0,'127.0.0.1',()=>{console.log('SYNTHETIC ONLY: no real identity, consent, backend or persistence');console.log('https://127.0.0.1:'+s.address().port+'/form-assign.html?source=api&caseId=20000000-0000-4000-8000-000000000001');}));}
