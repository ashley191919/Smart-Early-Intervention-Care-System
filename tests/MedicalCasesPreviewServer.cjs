'use strict';
// Read-only loopback acceptance fixture. Synthetic auth and cases; no real session, API proxy or database.
const {createPreviewServer}=require('./StaffLoginEntryPreviewServer.cjs');
const fixture=require('./MedicalCaseSearchFixture.cjs');
function createCasePreviewServer(){
 const server=createPreviewServer(),staticHandler=server.listeners('request')[0];server.removeAllListeners('request');
 server.on('request',async(req,res)=>{
  const url=new URL(req.url,'http://127.0.0.1');
  const json=(body,status=200)=>{res.writeHead(status,{'Cache-Control':'no-store','Content-Type':'application/json; charset=utf-8'});res.end(JSON.stringify(body));};
  if(req.method!=='GET')return json({code:'READ_ONLY_ACCEPTANCE_FIXTURE'},503);
  if(url.pathname==='/api/auth/me')return json({userId:'30000000-0000-4000-8000-000000000001',username:'synthetic-acceptance-only',role:'CASE_MANAGER',permissions:['case.read']});
  if(url.pathname==='/api/cases/search'){
   const ref=new URL(req.headers.referer||'http://127.0.0.1'),raw=ref.searchParams.get('count'),count=raw===null?24:Number(raw);
   if(![0,1,10,11,24,63].includes(count))return json({},400);
   const f=fixture.setup('manager',{count,long:ref.searchParams.get('fixture')==='long'}),result=await f.respond(Object.fromEntries(url.searchParams));return json(result.body,result.status);
  }
  return staticHandler(req,res);
 });
 return server;
}
module.exports={createCasePreviewServer};
if(require.main===module){const server=createCasePreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('READ-ONLY SYNTHETIC CASE UI ACCEPTANCE; NOT REAL LOGIN OR PERSISTENCE');console.log('http://127.0.0.1:'+server.address().port+'/cases.html?source=api');});process.on('SIGINT',()=>server.close());}
