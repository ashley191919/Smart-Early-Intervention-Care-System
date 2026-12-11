(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore);if(common)module.exports=value;else root.MedicalAppointments=value;})(typeof window==="object"?window:globalThis,function(core){
 "use strict";
 const types={initial:'INITIAL','follow-up':'FOLLOW_UP',other:'OTHER','early-intervention':'EARLY_INTERVENTION'};
 function validate(input,today){const fields={},value={assessmentDate:input?.assessmentDate,assessmentTime:input?.assessmentTime,assessmentType:types[input?.assessmentType],note:typeof input?.note==='string'?input.note.trim()||null:null};
  if(!core.date(today)||!core.date(value.assessmentDate)||value.assessmentDate<today)fields.assessmentDate='日期須為今天或之後。';
  if(typeof value.assessmentTime!=='string'||!/^([01]\d|2[0-3]):[0-5]\d$/.test(value.assessmentTime))fields.assessmentTime='請輸入有效時間。';
  if(!value.assessmentType)fields.assessmentType='請選擇評估類型。';if(input?.note!=null&&(typeof input.note!=='string'||input.note.length>500))fields.appointmentNote='備註最多 500 字。';
  if(Object.keys(fields).length)throw new core.OperationError(400,false,fields);return value;
 }
 function snapshot(x,caseId){if(!x||!core.uuid(x.appointmentId)||x.caseId!==caseId||!core.date(x.assessmentDate)||!/^([01]\d|2[0-3]):[0-5]\d$/.test(x.assessmentTime)||!Object.values(types).includes(x.assessmentType)||!core.optional(x.note)||!['SCHEDULED','CANCELLED'].includes(x.status)||!core.revision(x.revision))core.invalid();return x;}
 function dto(x,caseId){snapshot(x,caseId);if(!core.audit(x)||!Array.isArray(x.history)||!x.history.length)core.invalid();const seen=new Set();
  for(const h of x.history){if(!core.uuid(h.changeId)||seen.has(h.changeId)||h.appointmentId!==x.appointmentId||!core.uuid(h.changedByUserId)||!core.utc(h.changedAtUtc)||!core.revision(h.revision)||h.revision>x.revision||!['CREATED','UPDATED','CANCELLED'].includes(h.changeType))core.invalid();seen.add(h.changeId);
   snapshot(h.after,caseId);if(h.after.appointmentId!==x.appointmentId||h.after.revision!==h.revision)core.invalid();if(h.before!==null){snapshot(h.before,caseId);if(h.before.appointmentId!==x.appointmentId||h.before.revision+1!==h.revision)core.invalid();}else if(h.changeType!=='CREATED'||h.revision!==1)core.invalid();}
  return structuredClone(x);
 }
 function createClient(options={}){const request=core.createRequest(options),size=options.pageSize??20;return Object.freeze({id:r=>r.appointmentId,
  async current(caseId){if(!core.uuid(caseId))throw new core.OperationError(400);const raw=await request(`/api/cases/${caseId}/appointments/current`);const x=raw?.appointment;if(x===null)return null;if(!x||!core.uuid(x.appointmentId)||!core.date(x.assessmentDate)||!/^([01]\d|2[0-3]):[0-5]\d(?::00)?$/.test(x.assessmentTime)||!Object.values(types).includes(x.assessmentType)||x.status!=='SCHEDULED'||!core.revision(x.revision))core.invalid();return x;},
  async list(caseId,page=1){if(!core.uuid(caseId)||!Number.isInteger(page)||page<1||page>100000||!Number.isInteger(size)||size<1||size>100)throw new core.OperationError(400);const values=await request(`/api/cases/${caseId}/appointments?page=${page}&pageSize=${size}`);if(!Array.isArray(values)||values.length>size)core.invalid();const rows=values.map(x=>dto(x,caseId));if(new Set(rows.map(r=>r.appointmentId)).size!==rows.length)core.invalid();return rows;},
  async mutate(caseId,action,row,input){if(!core.uuid(caseId)||!['create','update','cancel'].includes(action))throw new core.OperationError(400);let body,method,path=`/api/cases/${caseId}/appointments`,expected=200;
   if(action==='create'){body=validate(input,(options.today||core.today)());method='POST';expected=201;}
   else{if(!row||row.caseId!==caseId||!core.uuid(row.appointmentId)||row.status!=='SCHEDULED'||!core.revision(row.revision)||row.revision===4294967295)throw new core.OperationError(409);path+='/'+row.appointmentId;body=action==='cancel'?{expectedRevision:row.revision}:{...validate(input,(options.today||core.today)()),expectedRevision:row.revision};method=action==='cancel'?'POST':'PUT';if(action==='cancel')path+='/cancel';}
   const raw=await request(path,{method,body,expected});try{const result=dto(raw,caseId);if(row&&(result.appointmentId!==row.appointmentId||result.revision!==row.revision+1)||!row&&result.revision!==1||result.status!==(action==='cancel'?'CANCELLED':'SCHEDULED')||Object.keys(body).some(k=>k!=='expectedRevision'&&result[k]!==body[k]))core.invalid();return result;}catch{throw new core.OperationError(0,true);}
  }
 });}
 return Object.freeze({validate,dto,createClient,readPermission:'case.appointment.read',writePermission:'case.appointment.write'});
});
