'use strict';
// Local, read-only UI acceptance fixture. Synthetic responses are not real sessions or persisted data.
// No API Host, secrets, database, writes, or proxying. Never deploy this server.
const http=require('node:http'),fs=require('node:fs/promises'),path=require('node:path');
const fixture=require('./MedicalDashboardFixture.cjs');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot');
function createPreviewServer(){return http.createServer(async(req,res)=>{
 res.setHeader('Cache-Control','no-store');
 const url=new URL(req.url,'http://127.0.0.1');
 const json=(value,status=200)=>{res.writeHead(status,{'Content-Type':'application/json; charset=utf-8'});res.end(JSON.stringify(value));};
 if(req.method!=='GET')return json({code:'READ_ONLY_ACCEPTANCE_FIXTURE'},503);
 if(url.pathname==='/api/auth/me')return json({userId:'30000000-0000-4000-8000-000000000001',username:'synthetic-acceptance-only',role:'CASE_MANAGER',permissions:['case.dashboard.read']});
 if(url.pathname==='/api/medical/dashboard'){
  const filter=url.searchParams.get('filter')||'all';if(!['all','pending-contact','in-progress','completed'].includes(filter))return json({},400);
  const summary=fixture.summary(),reminders=fixture.reminders(filter);
  const scenario=new URL(req.headers.referer||'http://127.0.0.1').searchParams.get('fixture');
  reminders.items.forEach((r,i)=>{r.caseCode='CASE-ACCEPTANCE-'+String(i+1).padStart(3,'0');r.displayName=r.caseCode;r.title=['評估預約','後續待辦','待填問卷'][i%3];r.kind=['APPOINTMENT','FOLLOW_UP','QUESTIONNAIRE'][i%3];});
  if(scenario==='long')reminders.items.forEach((r,i)=>{r.caseCode+='-長識別碼'.repeat(20);if(i===0){r.displayName='歐○'+ '○'.repeat(40)+'安';r.assessmentDate='2026-12-20';}});
  if(filter==='all'){reminders.items=url.searchParams.has('cursor')?reminders.items.slice(3):reminders.items.slice(0,3);reminders.nextCursor=url.searchParams.has('cursor')?null:'opaque+/=';}
  if(scenario==='empty'){reminders.items=[];reminders.totalCount=0;reminders.nextCursor=null;}
  return json({summary,reminders});
 }
 if(url.pathname.startsWith('/api/'))return json({code:'NO_REAL_API_IN_ACCEPTANCE_FIXTURE'},503);
 try{
  const pathname=url.pathname==='/'?'/staff-dashboard.html':decodeURIComponent(url.pathname),file=path.resolve(root,'.'+pathname);
  if(!file.startsWith(root+path.sep))return json({},404);
  const body=await fs.readFile(file),type={'.html':'text/html; charset=utf-8','.js':'text/javascript; charset=utf-8','.css':'text/css; charset=utf-8','.png':'image/png','.svg':'image/svg+xml'}[path.extname(file)]||'application/octet-stream';
  res.writeHead(200,{'Content-Type':type});res.end(body);
 }catch{return json({},404);}
});}
module.exports={createPreviewServer};
if(require.main===module){const server=createPreviewServer();server.listen(0,'127.0.0.1',()=>{console.log('READ-ONLY SYNTHETIC UI ACCEPTANCE; NOT REAL LOGIN OR SAVED DATA');console.log('http://127.0.0.1:'+server.address().port+'/staff-dashboard.html?source=api');});process.on('SIGINT',()=>server.close());}
