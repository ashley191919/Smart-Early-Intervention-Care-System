(function(root,factory){const c=typeof module==="object"&&module.exports;const v=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore,c?require("./medical-api.js"):root.MedicalApi);if(c)module.exports=v;else root.MedicalCaseStatus=v;})(typeof window==="object"?window:globalThis,function(core,api){
 "use strict";
 const labels=Object.freeze({NEW:'新建',TO_CONTACT:'待聯繫',APPOINTED:'已預約',WAITING_FORM:'待填表',FORM_COMPLETED:'表單已完成',COMPLETED:'已結案'});
 const targets=Object.freeze({NEW:'TO_CONTACT',TO_CONTACT:'APPOINTED',APPOINTED:'WAITING_FORM',FORM_COMPLETED:'COMPLETED'});
 function history(raw,id,page,size){if(!raw||raw.caseId!==id||raw.page!==page||raw.pageSize!==size||!Number.isInteger(raw.totalCount)||raw.totalCount<0||!Array.isArray(raw.items)||raw.items.length>size)core.invalid();const ids=new Set();
  for(const x of raw.items){if(!core.uuid(x.historyId)||ids.has(x.historyId)||x.caseId!==id||!Object.hasOwn(labels,x.oldStatus)||!Object.hasOwn(labels,x.newStatus)||x.oldStatus===x.newStatus||!core.utc(x.changedAtUtc)||!['MANUAL','QUESTIONNAIRE_COMPLETION','SYSTEM_WORKFLOW'].includes(x.triggerSource)||x.reason!==null&&typeof x.reason!=='string')core.invalid();ids.add(x.historyId);}
  return {page,size,totalCount:raw.totalCount,items:raw.items.map(x=>Object.fromEntries(['historyId','caseId','oldStatus','newStatus','changedAtUtc','triggerSource','reason'].map(k=>[k,x[k]])))};
 }
 function createClient(options={}){const request=core.createRequest(options),size=options.pageSize??10;return Object.freeze({id:r=>r.caseId,
  async list(id,page=1){if(!core.uuid(id)||!Number.isInteger(page)||page<1||!Number.isInteger(size)||size<1||size>100)throw new core.OperationError(400);const [raw,h]=await Promise.all([request(`/api/cases/${id}`),request(`/api/cases/${id}/status-history?page=${page}&pageSize=${size}`)]);const c=api.caseDto(raw);if(c.caseId!==id)core.invalid();return [{caseId:id,status:c.caseStatus,history:history(h,id,page,size)}];},
  async mutate(id,action,row,input){if(action!=='update'||!core.uuid(id)||!row||row.caseId!==id)throw new core.OperationError(400);if(targets[row.status]!==input?.newStatus)throw new core.OperationError(409);if(input.reason!==null&&typeof input.reason!=='string')throw new core.OperationError(400);const body={newStatus:input.newStatus,reason:input.reason};const value=await request(`/api/cases/${id}/status`,{method:'PATCH',body});
   if(!value||value.caseId!==id||value.oldStatus!==row.status||value.newStatus!==body.newStatus||!core.uuid(value.historyId)||!core.utc(value.changedAtUtc)||value.reason!==body.reason)throw new core.OperationError(0,true);return value;
  }
 });}
 return Object.freeze({labels,targets,history,createClient,readPermission:'case.status_history.read',writePermission:'case.status.update'});
});
