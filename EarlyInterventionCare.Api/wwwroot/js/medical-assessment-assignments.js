(function(root,factory){const c=typeof module==='object'&&module.exports;const value=factory(c?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore);if(c)module.exports=value;else root.MedicalAssessmentAssignments=value;})(typeof window==='object'?window:globalThis,function(core){
 'use strict';const readPermission='case.assignment.read',writePermission='case.assignment.manage',rev=x=>Number.isInteger(x)&&x>=0&&x<=4294967295;
 function item(x,revision){if(!x||![x.assignmentId,x.evaluatorUserId,x.assignedByUserId].every(core.uuid)||!core.utc(x.assignedAtUtc)||!core.revision(x.assignedRevision)||x.assignedRevision>revision)core.invalid();
  if(x.revokedAtUtc===null){if(x.revokedByUserId!==null||x.revokedRevision!==null)core.invalid();}
  else if(!core.utc(x.revokedAtUtc)||!core.uuid(x.revokedByUserId)||!core.revision(x.revokedRevision)||x.revokedRevision<=x.assignedRevision||x.revokedRevision>revision||x.revokedAtUtc<x.assignedAtUtc)core.invalid();return {...x};}
 function adapt(x,id){if(!x||x.caseId!==id||!rev(x.revision)||!Array.isArray(x.current)||!Array.isArray(x.history))core.invalid();
  const history=x.history.map(i=>item(i,x.revision)),current=x.current.map(i=>item(i,x.revision));
  if(new Set(history.map(i=>i.assignmentId)).size!==history.length||new Set(current.map(i=>i.evaluatorUserId)).size!==current.length||
   x.revision===0&&history.length||x.revision>0&&!history.length||current.some(i=>i.revokedAtUtc!==null)||
   JSON.stringify([...current].sort((a,b)=>a.assignmentId.localeCompare(b.assignmentId)))!==JSON.stringify(history.filter(i=>i.revokedAtUtc===null).sort((a,b)=>a.assignmentId.localeCompare(b.assignmentId))))core.invalid();
  return {caseId:id,revision:x.revision,current,history};
 }
 function createClient(options={}){const request=core.createRequest(options);const path=id=>{if(!core.uuid(id))throw new core.OperationError(400);return `/api/cases/${id}/assessment-assignments`;};return {
  async read(id){return adapt(await request(path(id)),id);},
  async list(id){return [await this.read(id)];},id:x=>x.caseId,
  async candidates(id,search='',page=1){if(typeof search!=='string'||search.length>100||!Number.isInteger(page)||page<1||page>100000)throw new core.OperationError(400);
   const rows=await request(path(id)+'/candidates?'+new URLSearchParams({search,page,pageSize:20}));
   if(!Array.isArray(rows)||rows.length>20||new Set(rows.map(r=>r?.userId)).size!==rows.length||rows.some(r=>!r||!core.uuid(r.userId)||['displayName','professionalType','specialty'].some(k=>typeof r[k]!=='string'||!r[k].trim()||r[k].length>500)))core.invalid();return rows.map(r=>({...r}));},
  async history(id){const x=await request(path(id)+'/history');if(!x||x.caseId!==id||!rev(x.revision)||!Array.isArray(x.history))core.invalid();return adapt({...x,current:x.history.filter(r=>r.revokedAtUtc===null)},id);},
  async mutate(id,action,row,input){if(!row||row.caseId!==id||!rev(row.revision))throw new core.OperationError(400);let suffix='',method='POST',body;
   if(action==='add'){if(!core.uuid(input)||row.current.some(i=>i.evaluatorUserId===input))throw new core.OperationError(409);body={evaluatorUserId:input,expectedRevision:row.revision};}
   else if(action==='replace'){if(!Array.isArray(input)||input.some(i=>!core.uuid(i))||new Set(input).size!==input.length)throw new core.OperationError(400);method='PUT';body={evaluatorUserIds:input,expectedRevision:row.revision};}
   else if(action==='revoke'){if(!core.uuid(input)||!row.current.some(i=>i.assignmentId===input))throw new core.OperationError(409);suffix='/'+input+'/revoke';body={expectedRevision:row.revision};}
   else throw new core.OperationError(400);
   let x;try{x=adapt(await request(path(id)+suffix,{method,body}),id);if(x.revision<=row.revision&&JSON.stringify(x.current)!==JSON.stringify(row.current))core.invalid();}catch(e){if(e instanceof core.OperationError&&e.status!==0)throw e;throw new core.OperationError(0,true);}return x;
  }
 };}
 return Object.freeze({createClient,adapt,readPermission,writePermission});
});
