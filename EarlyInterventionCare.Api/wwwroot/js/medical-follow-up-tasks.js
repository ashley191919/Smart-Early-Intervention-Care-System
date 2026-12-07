(function(root,factory){const c=typeof module==="object"&&module.exports;const v=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore);if(c)module.exports=v;else root.MedicalFollowUpTasks=v;})(typeof window==="object"?window:globalThis,function(core){
 "use strict";
 const types={contact:'CONTACT',appointment:'APPOINTMENT',form:'FORM'},priorities={normal:'NORMAL',high:'HIGH'};
 function validate(input,today,row){const fields={},value={taskName:typeof input?.taskName==='string'?input.taskName.trim():'',taskType:types[input?.taskType],dueDate:input?.dueDate,priority:priorities[input?.priority],note:typeof input?.note==='string'?input.note.trim()||null:null};
  if(!value.taskName||input.taskName.length>100)fields.caseTodoName='待辦名稱為必填，最多 100 字。';if(!value.taskType)fields.caseTodoType='請選擇聯絡、預約或表單。';if(!value.priority)fields.caseTodoPriority='請選擇優先程度。';
  if(!core.date(today)||!core.date(value.dueDate)||(value.dueDate<today&&value.dueDate!==row?.dueDate))fields.caseTodoDueDate='新增或變更日期時須為今天或之後。';if(input?.note!=null&&(typeof input.note!=='string'||input.note.length>500))fields.caseTodoNote='備註最多 500 字。';
  if(row?.sourceContactRecordId&&value.taskType!=='CONTACT')fields.caseTodoType='有聯絡來源的待辦須維持聯絡類型。';
  if(Object.keys(fields).length)throw new core.OperationError(400,false,fields);return value;
 }
 function dto(x,id){if(!x||!core.uuid(x.followUpTaskId)||x.caseId!==id||typeof x.taskName!=='string'||!x.taskName.trim()||x.taskName.length>100||!Object.values(types).includes(x.taskType)||!core.date(x.dueDate)||!Object.values(priorities).includes(x.priority)||!['PENDING','COMPLETED','CANCELLED'].includes(x.status)||!core.optional(x.note)||x.sourceContactRecordId!==null&&(!core.uuid(x.sourceContactRecordId)||x.taskType!=='CONTACT')||!core.revision(x.revision)||!core.audit(x)||typeof x.isOverdue!=='boolean')core.invalid();return structuredClone(x);}
 function createClient(options={}){const request=core.createRequest(options),size=options.pageSize??20;return Object.freeze({id:r=>r.followUpTaskId,
  async list(id,page=1){if(!core.uuid(id)||!Number.isInteger(page)||page<1||page>100000||!Number.isInteger(size)||size<1||size>100)throw new core.OperationError(400);const raw=await request(`/api/cases/${id}/follow-up-tasks?page=${page}&pageSize=${size}`);if(!Array.isArray(raw)||raw.length>size)core.invalid();const rows=raw.map(x=>dto(x,id));if(new Set(rows.map(r=>r.followUpTaskId)).size!==rows.length)core.invalid();return rows;},
  async mutate(id,action,row,input){if(!core.uuid(id)||!['create','update','complete','cancel'].includes(action))throw new core.OperationError(400);let body,path=`/api/cases/${id}/follow-up-tasks`,method,expected=200;
   if(action==='create'){body={...validate(input,(options.today||core.today)()),sourceContactRecordId:null};method='POST';expected=201;}
   else{if(!row||row.caseId!==id||!core.uuid(row.followUpTaskId)||row.status!=='PENDING'||!core.revision(row.revision)||row.revision===4294967295)throw new core.OperationError(409);path+='/'+row.followUpTaskId;body=action==='update'?{...validate(input,(options.today||core.today)(),row),expectedRevision:row.revision}:{expectedRevision:row.revision};method=action==='update'?'PUT':'POST';if(action!=='update')path+='/'+action;}
   const raw=await request(path,{method,body,expected});try{const value=dto(raw,id);if(row&&(value.followUpTaskId!==row.followUpTaskId||value.revision!==row.revision+1||value.sourceContactRecordId!==row.sourceContactRecordId)||!row&&value.revision!==1||value.status!==({complete:'COMPLETED',cancel:'CANCELLED'}[action]||'PENDING')||Object.keys(body).some(k=>k!=='expectedRevision'&&value[k]!==body[k]))core.invalid();return value;}catch{throw new core.OperationError(0,true);}
  }
 });}
 return Object.freeze({validate,dto,createClient,readPermission:'case.follow_up_task.read',writePermission:'case.follow_up_task.write'});
});
