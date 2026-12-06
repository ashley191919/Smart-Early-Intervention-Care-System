(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-api.js"):root.MedicalApi);if(common)module.exports=value;else root.MedicalParentResult=value;})(typeof window==="object"?window:globalThis,function(api){
 "use strict";
 function adapt(value,caseId,taskId){
  if(!value||value.caseId!==caseId||value.taskId!==taskId||!api.uuid(value.responseId)||!api.uuid(value.questionnaireVersionId)||typeof value.submittedAtUtc!=='string'||!/^\d{4}-\d{2}-\d{2}T(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?Z$/.test(value.submittedAtUtc)||!Number.isFinite(Date.parse(value.submittedAtUtc))||new Date(value.submittedAtUtc).toISOString().slice(0,19)!==value.submittedAtUtc.slice(0,19)||!Array.isArray(value.answers)||value.answers.length>2000)throw new api.MedicalApiError(0,'INVALID_RESPONSE');
  const ids=new Set(),answers=value.answers.map(a=>{if(!a||typeof a.questionId!=='string'||!a.questionId.trim()||a.questionId.length>200||ids.has(a.questionId)||typeof a.optionValue!=='string'||a.optionValue.length>32767)throw new api.MedicalApiError(0,'INVALID_RESPONSE');ids.add(a.questionId);return {questionId:a.questionId,optionValue:a.optionValue};});
  return {responseId:value.responseId,caseId,taskId,questionnaireVersionId:value.questionnaireVersionId,submittedAtUtc:value.submittedAtUtc,answers};
 }
 function createClient({cookieFetch}={}){return Object.freeze({async read(caseId,taskId){if(!api.uuid(caseId)||!api.uuid(taskId)||typeof cookieFetch!=='function')throw new api.MedicalApiError(400,'INVALID_INPUT');const response=await cookieFetch(`/api/cases/${caseId}/tasks/${taskId}/parent-result`,{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});const data=await api.readJson(response);if(response.status!==200)throw new api.MedicalApiError(0,'INVALID_RESPONSE');return adapt(data,caseId,taskId);}});}
 function present(doc,value){const text=(id,v)=>{doc.getElementById(id).textContent=v;};
  text('response-name','家長問卷原始填答');text('response-version',value.questionnaireVersionId);text('response-case-code',value.caseId);text('response-case-name','未提供');text('response-role','家長');text('response-submitted',new Date(value.submittedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'}));text('response-status','已提交');text('response-question-count',value.answers.length+' 筆答案');text('response-score-status','未提供計分');text('response-score-note','依提交版本保留原始答案；目前結果 API 未提供題目文字、選項標籤或判讀。');text('response-observation','此結果 API 未提供補充觀察。');
  doc.getElementById('response-score-cards').replaceChildren();doc.getElementById('response-score-cards').hidden=true;
  const meta=doc.getElementById('response-score-meta');meta.replaceChildren();meta.hidden=false;
  for(const [label,v] of [['回應識別碼',value.responseId],['任務識別碼',value.taskId]]){const row=doc.createElement('div'),dt=doc.createElement('dt'),dd=doc.createElement('dd');dt.textContent=label;dd.textContent=v;row.append(dt,dd);meta.append(row);}
  const list=doc.getElementById('response-questions');list.replaceChildren();
  for(const a of value.answers){const li=doc.createElement('li');li.className='response-question';const h=doc.createElement('h3');h.className='response-question-heading';h.textContent=a.questionId;const answer=doc.createElement('p');answer.className='response-question-text';answer.textContent=a.optionValue;li.append(h,answer);list.append(li);}
  doc.getElementById('response-demo-label').hidden=true;doc.getElementById('response-respondent-row').hidden=true;doc.getElementById('response-score-note').hidden=false;
  doc.querySelectorAll('.response-export button').forEach(b=>b.disabled=true);
 }
 return Object.freeze({adapt,createClient,present});
});
