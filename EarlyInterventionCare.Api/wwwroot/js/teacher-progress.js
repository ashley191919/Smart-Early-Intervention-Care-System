(function(root,factory){
 const common=typeof module==='object'&&module.exports;
 const api=factory(common?require('../parent-mvp/js/form-fields.js'):root.EarlyCareFormFields);
 if(common)module.exports=api;else root.TeacherProgress=api;
})(typeof window==='object'?window:globalThis,function(fields){
 'use strict';
 async function load(form,request){
  const route='/tasks/'+encodeURIComponent(form.taskId);
  const response=await request(route+'/draft');
  if(response.status===409){
   const receipt=await request(route+'/receipt');
   if(!receipt.ok)throw new Error('進度查詢失敗');
   const r=await receipt.json();
   if(r.taskId!==form.taskId||r.questionnaireVersionId!==form.versionId||r.taskStatus!=='SUBMITTED'||!Number.isFinite(Date.parse(r.submittedAtUtc)))throw new Error('進度回應不符');
   return {answers:{},savedAt:null,submittedAt:Date.parse(r.submittedAtUtc),dirty:false};
  }
  if(!response.ok)throw new Error('進度查詢失敗');
  const d=await response.json(),questions=form.definition?.questions;
  if(d.taskId!==form.taskId||d.questionnaireVersionId!==form.versionId||!['PENDING','IN_PROGRESS'].includes(d.taskStatus)||!Array.isArray(d.answers)||!Array.isArray(questions)||!questions.every(fields.valid)||
   (d.updatedAtUtc!==null&&!Number.isFinite(Date.parse(d.updatedAtUtc))))throw new Error('進度回應不符');
  const values={},seen=new Set();
  for(const a of d.answers){const q=questions.find(q=>q.questionId===a.questionId);
   if(!q||seen.has(a.questionId)||!fields.validAnswer(q,a.optionValue))throw new Error('草稿答案不符');
   seen.add(a.questionId);values[a.questionId]=a.optionValue;
  }
  const answers={};questions.forEach((q,i)=>{if(values[q.questionId]!==undefined&&fields.enabled(q,values))answers[i]=values[q.questionId];});
  return {taskId:form.taskId,answers,savedAt:d.updatedAtUtc===null?null:Date.parse(d.updatedAtUtc),submittedAt:null,dirty:false};
 }
 return Object.freeze({load});
});
