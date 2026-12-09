'use strict';
// Local read-only synthetic UI acceptance. No production identity, persistence, proxy or database.
const {createPreviewServer}=require('./StaffLoginEntryPreviewServer.cjs'),fixture=require('./MedicalBasicTabFixture.cjs');
function createBasicPreviewServer(){const server=createPreviewServer(),staticHandler=server.listeners('request')[0];server.removeAllListeners('request');server.on('request',(req,res)=>{
 const url=new URL(req.url,'http://127.0.0.1');
 if(url.pathname.startsWith('/api/')){const ref=new URL(req.headers.referer||'http://127.0.0.1'),f=fixture.create({role:ref.searchParams.get('role')||'CASE_MANAGER',edit:ref.searchParams.get('edit')!=='false',contact:ref.searchParams.get('contact')||'contact',long:ref.searchParams.has('long')}),r=f.respond(url.pathname,req.method);res.writeHead(r.status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store'});res.end(JSON.stringify(r.body));return;}
 return staticHandler(req,res);
});return server;}
module.exports={createBasicPreviewServer};
if(require.main===module){const server=createBasicPreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('READ-ONLY SYNTHETIC BASIC TAB ACCEPTANCE; NOT REAL LOGIN OR PERSISTENCE');console.log('http://127.0.0.1:'+server.address().port+'/case-detail.html?source=api&caseId='+fixture.create().record.caseId);});process.on('SIGINT',()=>server.close());}
