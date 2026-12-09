'use strict';
// Loopback synthetic invitation UI fixture. No real email, credentials, database or persistence.
const {createPreviewServer}=require('./StaffLoginEntryPreviewServer.cjs'),fixture=require('./MedicalBindingCardFixture.cjs');
function createBindingPreviewServer(){const server=createPreviewServer(),staticHandler=server.listeners('request')[0];server.removeAllListeners('request');server.on('request',(req,res)=>{
 const url=new URL(req.url,'http://127.0.0.1');if(url.pathname.startsWith('/api/')){const ref=new URL(req.headers.referer||'http://127.0.0.1'),f=fixture.create({binding:ref.searchParams.get('binding')||'UNBOUND',role:ref.searchParams.get('role')||'CASE_MANAGER',noGuardian:ref.searchParams.has('noGuardian'),mismatch:ref.searchParams.has('mismatch'),issueCode:Number(ref.searchParams.get('issueCode'))||200}),r=f.respond(url.pathname,req.method,req.headers);res.writeHead(r.status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store'});res.end(JSON.stringify(r.body));return;}
 return staticHandler(req,res);
});return server;}
module.exports={createBindingPreviewServer};
if(require.main===module){const server=createBindingPreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('SYNTHETIC BINDING CARD ACCEPTANCE; NO REAL INVITATION, EMAIL OR SAVED DATA');console.log('http://127.0.0.1:'+server.address().port+'/case-detail.html?source=api&caseId='+fixture.create().record.caseId);});process.on('SIGINT',()=>server.close());}
