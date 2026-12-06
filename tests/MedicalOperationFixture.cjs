"use strict";
const http=require('node:http');
const id='20000000-0000-4000-8000-000000000001',actor='30000000-0000-4000-8000-000000000001',recordId='40000000-0000-4000-8000-000000000001',time='2026-12-06T00:00:00Z';
const audit={createdByUserId:actor,updatedByUserId:actor,createdAtUtc:time,updatedAtUtc:time};
const caseDto=()=>({...require('./MedicalCaseFixtures.cjs').records[0],caseId:id,caseStatus:'NEW'});
function setup(kind){let rows=[],writes=0,status=0,getStatus=0,current='NEW',history=[],sequence=0;const calls=[];
 const guid=()=> '50000000-0000-4000-8000-'+String(++sequence).padStart(12,'0');
 const snapshot=r=>Object.fromEntries(['appointmentId','caseId','assessmentDate','assessmentTime','assessmentType','note','status','revision'].map(k=>[k,r[k]]));
 const handler=async(req,res,url)=>{let raw='';for await(const c of req)raw+=c;const body=raw?JSON.parse(raw):null;calls.push({method:req.method,path:url.pathname,body,headers:req.headers});const write=req.method!=='GET';if(write)writes++;
  const reply=(s,b)=>{res.writeHead(s,{'Content-Type':'application/json'});res.end(JSON.stringify(b));};
  if(!url.pathname.startsWith('/api/cases/'+id))return reply(404,{message:'SECRET'});
  if((write&&status)||(!write&&getStatus))return reply(write?status:getStatus,{message:'SECRET'});
  if(kind==='status'){
   if(req.method==='GET'&&!url.pathname.endsWith('status-history'))return reply(200,{...caseDto(),caseStatus:current});
   if(req.method==='GET'){const page=+url.searchParams.get('page'),size=+url.searchParams.get('pageSize');return reply(200,{caseId:id,page,pageSize:size,totalCount:history.length,items:history.slice((page-1)*size,page*size)});}
   const old=current;current=body.newStatus;const entry={historyId:guid(),caseId:id,oldStatus:old,newStatus:current,changedAtUtc:time,triggerSource:'MANUAL',reason:body.reason};history.unshift(entry);return reply(200,{...entry});
  }
  if(req.method==='GET'){const page=+url.searchParams.get('page'),size=+url.searchParams.get('pageSize');return reply(200,rows.slice((page-1)*size,page*size));}
  const last=url.pathname.split('/').at(-1),key=kind==='appointments'?'appointmentId':'followUpTaskId';let row;
  if(req.method==='POST'&&last===kind){row=kind==='appointments'?{appointmentId:guid(),caseId:id,...body,status:'SCHEDULED',revision:1,...audit,history:[]}:{followUpTaskId:guid(),caseId:id,...body,status:'PENDING',revision:1,...audit,isOverdue:false};rows.unshift(row);}
  else{const value=rows.find(r=>r[key]===(req.method==='PUT'?last:url.pathname.split('/').at(-2)));if(!value)return reply(404,{});if(value.revision!==body.expectedRevision)return reply(409,{});row=value;}
  const before=kind==='appointments'&&row.revision>0&&!(req.method==='POST'&&last===kind)?snapshot(row):null;
  if(before||!(req.method==='POST'&&last===kind)){row.revision++;if(req.method==='PUT'){const {expectedRevision,...fields}=body;Object.assign(row,fields);}else row.status=last==='cancel'?'CANCELLED':'COMPLETED';}
  if(kind==='appointments')row.history.push({changeId:guid(),appointmentId:row.appointmentId,changeType:before?(last==='cancel'?'CANCELLED':'UPDATED'):'CREATED',before,after:snapshot(row),changedByUserId:actor,changedAtUtc:time,revision:row.revision});
  return reply(req.method==='POST'&&last===kind?201:200,row);
 };
 return {handler,calls,writes:()=>writes,setStatus:s=>status=s,setGetStatus:s=>getStatus=s,setRows:r=>rows=r,rows:()=>rows,current:()=>current};
}
async function fixture(kind,run){const state=setup(kind),server=http.createServer((req,res)=>state.handler(req,res,new URL(req.url,'http://mock')));await new Promise(r=>server.listen(0,'127.0.0.1',r));try{await run({...state,cookieFetch:(p,o)=>fetch('http://127.0.0.1:'+server.address().port+p,o)});}finally{server.closeAllConnections();await new Promise(r=>server.close(r));}}
module.exports={id,actor,recordId,time,audit,fixture,setup,caseDto};
