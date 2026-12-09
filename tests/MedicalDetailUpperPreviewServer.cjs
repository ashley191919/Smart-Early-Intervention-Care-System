'use strict';
// Loopback, read-only, synthetic UI acceptance. No real sessions, credentials, proxy or database.
const {createPreviewServer}=require('./StaffLoginEntryPreviewServer.cjs'),fixture=require('./MedicalDetailUpperFixture.cjs');
function createDetailPreviewServer(){const server=createPreviewServer(),staticHandler=server.listeners('request')[0];server.removeAllListeners('request');server.on('request',(req,res)=>{
 const url=new URL(req.url,'http://127.0.0.1');
 if(url.pathname.startsWith('/api/')){const ref=new URL(req.headers.referer||'http://127.0.0.1'),options={role:ref.searchParams.get('role')||'CASE_MANAGER',assign:ref.searchParams.get('assign')!=='false',round:ref.searchParams.get('round')||undefined,status:ref.searchParams.get('status')||'WAITING_FORM',long:ref.searchParams.has('long')};const f=fixture.create(options),r=f.respond(url.pathname,req.method);res.writeHead(r.status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store'});res.end(JSON.stringify(r.body));return;}
 return staticHandler(req,res);
});return server;}
module.exports={createDetailPreviewServer};
if(require.main===module){const server=createDetailPreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('READ-ONLY SYNTHETIC DETAIL UI ACCEPTANCE; NOT REAL LOGIN OR PERSISTENCE');console.log('http://127.0.0.1:'+server.address().port+'/case-detail.html?source=api&caseId='+fixture.create().record.caseId);});process.on('SIGINT',()=>server.close());}
