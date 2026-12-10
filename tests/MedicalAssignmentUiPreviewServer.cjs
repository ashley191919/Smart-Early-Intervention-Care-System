'use strict';
const {createPreviewServer}=require('./StaffLoginEntryPreviewServer.cjs'),fixture=require('./MedicalAssignmentUiFixture.cjs');
function createAssignmentPreviewServer(){const server=createPreviewServer(),staticHandler=server.listeners('request')[0],scenarios=new Map();server.removeAllListeners('request');server.on('request',async(req,res)=>{
 const url=new URL(req.url,'http://127.0.0.1');if(!url.pathname.startsWith('/api/'))return staticHandler(req,res);
 const ref=new URL(req.headers.referer||'http://127.0.0.1'),key=ref.searchParams.get('fixture')||'default';if(!scenarios.has(key))scenarios.set(key,fixture.create({empty:key==='empty',long:key==='long',inactive:key==='inactive',paged:key==='paged',manage:key!=='readonly'}));
 let raw='';for await(const chunk of req)raw+=chunk;let body;try{body=raw?JSON.parse(raw):null;}catch{res.writeHead(400);res.end();return;}
 const r=scenarios.get(key).respond(url.pathname,req.method,body,url.searchParams);res.writeHead(r.status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store'});res.end(JSON.stringify(r.body));
 });return server;}
module.exports={createAssignmentPreviewServer};
if(require.main===module){const server=createAssignmentPreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('SYNTHETIC ASSIGNMENT UI ONLY; NO REAL IDENTITY, CONSENT, DB OR PERSISTENCE');console.log('http://127.0.0.1:'+server.address().port+'/case-detail.html?source=api&caseId='+fixture.create().record.caseId);});process.on('SIGINT',()=>server.close());}
