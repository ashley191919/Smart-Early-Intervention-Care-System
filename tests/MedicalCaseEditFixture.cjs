'use strict';
// In-memory synthetic API responses for isolated UI acceptance. No DB, proxy, real identity or persistence.
const base=require('./MedicalBasicTabFixture.cjs'),statusApi=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-status.js');
function create(options={}){
 const f=base.create(options),calls=[],history=[];
 f.record.caseStatus=options.status||'NEW';
 f.permissions.push('case.status_history.read');
 if(options.statusWrite!==false)f.permissions.push('case.status.update');
 let putStatus=0,patchStatus=0,getFailure=0,sequence=0;
 const respond=f.respond;
 f.respond=(pathname,method='GET',body=null,query=new URLSearchParams())=>{
  calls.push({pathname,method,body});
  if(pathname==='/api/auth/csrf')return {status:200,body:{requestToken:'synthetic-edit-csrf'}};
  if(pathname==='/api/cases/'+f.record.caseId){
   if(method==='GET')return getFailure?{status:getFailure,body:{}}:{status:200,body:structuredClone(f.record)};
   if(method==='PUT'){
    if(options.role&&options.role!=='CASE_MANAGER'||options.edit===false)return {status:403,body:{}};
    if(putStatus)return {status:putStatus,body:{}};
    if(body.revision!==f.record.revision)return {status:409,body:{}};
    Object.assign(f.record,body,{revision:body.revision+1});
    return {status:200,body:{...f.record,nationalId:null,primaryContact:undefined}};
   }
  }
  if(pathname.endsWith('/status-history')){const page=+(query.get('page')||1),pageSize=+(query.get('pageSize')||10);return {status:200,body:{caseId:f.record.caseId,page,pageSize,totalCount:history.length,items:history.slice((page-1)*pageSize,page*pageSize)}};}
  if(pathname.endsWith('/status')&&method==='PATCH'){
   if(options.role&&options.role!=='CASE_MANAGER'||options.statusWrite===false)return {status:403,body:{}};
   if(patchStatus)return {status:patchStatus,body:{}};
   if(statusApi.targets[f.record.caseStatus]!==body.newStatus)return {status:409,body:{}};
   const entry={caseId:f.record.caseId,historyId:'50000000-0000-4000-8000-'+String(++sequence).padStart(12,'0'),oldStatus:f.record.caseStatus,newStatus:body.newStatus,reason:body.reason,changedAtUtc:'2026-12-10T00:00:00Z',triggerSource:'MANUAL'};
   f.record.caseStatus=body.newStatus;history.unshift(entry);return {status:200,body:entry};
  }
  return respond(pathname,method);
 };
 return {...f,calls,history,setPut:s=>putStatus=s,setPatch:s=>patchStatus=s,setGet:s=>getFailure=s};
}
module.exports={create};
