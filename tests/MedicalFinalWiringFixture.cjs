'use strict';
// Browser-owned synthetic fixture. No API Host, shared database, real users or production grants.
const fs=require('node:fs/promises'),path=require('node:path');
const {contactRecord}=require('./MedicalPrimaryContactFixtures.cjs');
const baseTasks=require('./MedicalTaskFixtures.cjs').tasks;
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot'),origin='https://medical-final.invalid';
const all=['case.read','questionnaire.task.read','case.assignment.read','case.assignment.manage','form.assign','questionnaire.result.read','form.export'];
async function setup(browser,viewport,permissions=all){
 const context=await browser.newContext({viewport}),page=await context.newPage();let record=contactRecord('contact'),revision=0,history=[],status=0,sequence=0;
 const calls=[],errors=[];page.on('pageerror',e=>errors.push(e.message));
 const people=Array.from({length:21},(_,i)=>({userId:'90000000-0000-4000-8000-'+String(i+1).padStart(12,'0'),displayName:'合成人員'+String(i+1).padStart(2,'0'),professionalType:i%2?'THERAPIST':'DOCTOR',specialty:i%2?'語言評估':'兒童發展'}));
 const guid=()=> '80000000-0000-4000-8000-'+String(++sequence).padStart(12,'0'),actor='30000000-0000-4000-8000-000000000001',utc='2026-12-08T00:00:00Z';
 const data=()=>({caseId:record.caseId,revision,current:history.filter(h=>!h.revokedAtUtc),history});
 await page.route('**/*',async route=>{
  const req=route.request(),u=new URL(req.url()),p=u.pathname,method=req.method(),body=req.postDataJSON();if(u.origin!==origin)return route.abort();
  const json=(v,s=200,headers={})=>route.fulfill({status:s,headers:{'Content-Type':'application/json',...headers},body:JSON.stringify(v)});
  if(p.startsWith('/api/')){
   calls.push({p,method,body,query:Object.fromEntries(u.searchParams),headers:req.headers()});
   if(p==='/api/auth/me')return json({userId:actor,username:'隔離人員',role:'CASE_MANAGER',permissions});
   if(p==='/api/auth/csrf')return json({requestToken:'isolated-final-csrf'});
   if(p===`/api/cases/${record.caseId}`)return json(record);
   if(p.endsWith('/parent-binding-status'))return json({caseId:record.caseId,primaryGuardianId:record.primaryContact.guardianId,bindingStatus:'BOUND'});
   if(p.endsWith('/tasks'))return json([]);
   if(p.endsWith('/tasks/completion'))return json({caseId:record.caseId,totalTaskCount:0,requiredTaskCount:0,requiredSubmittedCount:0,requiredPendingCount:0,requiredInProgressCount:0,allRequiredSubmitted:false});
   if(p.includes('/assessment-assignments')){
    if(status)return json({code:'ISOLATED_ERROR'},status);
    if(!permissions.includes(method==='GET'?'case.assignment.read':'case.assignment.manage'))return json({code:'FORBIDDEN'},403);
    if(method==='GET'){
     if(p.endsWith('/candidates')){const term=u.searchParams.get('search')||'',num=+u.searchParams.get('page');return json(people.filter(x=>[x.displayName,x.specialty,x.professionalType].some(v=>v.includes(term))).slice((num-1)*20,num*20));}
     return json(p.endsWith('/history')?{caseId:record.caseId,revision,history}:data());
    }
    if(req.headers()['x-earlycare-csrf']!=='isolated-final-csrf')return json({},403);
    if(body.expectedRevision!==revision)return json({code:'REVISION_CONFLICT'},409);
    const current=data().current;
    const desired=p.endsWith('/revoke')?current.filter(x=>!p.includes(x.assignmentId)).map(x=>x.evaluatorUserId):method==='POST'?[...current.map(x=>x.evaluatorUserId),body.evaluatorUserId]:body.evaluatorUserIds;
    if(JSON.stringify([...desired].sort())!==JSON.stringify(current.map(x=>x.evaluatorUserId).sort())){
     revision++;history=history.map(h=>!h.revokedAtUtc&&!desired.includes(h.evaluatorUserId)?{...h,revokedByUserId:actor,revokedAtUtc:utc,revokedRevision:revision}:h);
     for(const id of desired.filter(id=>!current.some(x=>x.evaluatorUserId===id)))history.push({assignmentId:guid(),evaluatorUserId:id,assignedByUserId:actor,assignedAtUtc:utc,assignedRevision:revision,revokedByUserId:null,revokedAtUtc:null,revokedRevision:null});
    }return json(data());
   }
   return json({},404);
  }
  try{const file=path.resolve(root,'.'+p);if(!file.startsWith(root+path.sep))throw Error();return route.fulfill({body:await fs.readFile(file),contentType:{'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png'}[path.extname(file)]||'application/octet-stream'});}catch{return route.fulfill({status:404});}
 });
 return {context,page,calls,errors,people,id:record.caseId,permissions,setStatus:s=>status=s,data,conflict:()=>{revision++;},go:async(name)=>{await page.goto(origin+'/'+name);await page.waitForFunction(()=>window.StaffAuth?.getCurrentUser());}};
}
module.exports={setup,origin,all};
