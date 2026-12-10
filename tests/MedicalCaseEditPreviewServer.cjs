'use strict';
const {createPreviewServer}=require('./StaffLoginEntryPreviewServer.cjs'),fixture=require('./MedicalCaseEditFixture.cjs');
function createEditPreviewServer(){
 const server=createPreviewServer(),staticHandler=server.listeners('request')[0],f=fixture.create();server.removeAllListeners('request');
 server.on('request',async(req,res)=>{
  const url=new URL(req.url,'http://127.0.0.1');
  if(!url.pathname.startsWith('/api/'))return staticHandler(req,res);
  let raw='';for await(const chunk of req)raw+=chunk;
  let body;try{body=raw?JSON.parse(raw):null;}catch{res.writeHead(400);res.end();return;}
  const r=f.respond(url.pathname,req.method,body,url.searchParams);res.writeHead(r.status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store'});res.end(JSON.stringify(r.body));
 });return server;
}
module.exports={createEditPreviewServer};
if(require.main===module){const server=createEditPreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('SYNTHETIC UI ACCEPTANCE ONLY; NO REAL LOGIN, CONSENT, DB OR PERSISTENCE');console.log('http://127.0.0.1:'+server.address().port+'/case-edit.html?source=api&caseId='+fixture.create().record.caseId);});process.on('SIGINT',()=>server.close());}
