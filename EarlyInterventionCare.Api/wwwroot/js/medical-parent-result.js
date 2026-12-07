(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-api.js"):root.MedicalApi);if(common)module.exports=value;else root.MedicalParentResult=value;})(typeof window==="object"?window:globalThis,function(api){
 "use strict";
 function adapt(value,caseId,taskId){
  if(!value||value.caseId!==caseId||value.taskId!==taskId||!api.uuid(value.responseId)||!api.uuid(value.questionnaireVersionId)||typeof value.submittedAtUtc!=='string'||!/^\d{4}-\d{2}-\d{2}T(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?Z$/.test(value.submittedAtUtc)||!Number.isFinite(Date.parse(value.submittedAtUtc))||new Date(value.submittedAtUtc).toISOString().slice(0,19)!==value.submittedAtUtc.slice(0,19)||!Array.isArray(value.answers)||value.answers.length>2000)throw new api.MedicalApiError(0,'INVALID_RESPONSE');
  const ids=new Set(),answers=value.answers.map(a=>{if(!a||typeof a.questionId!=='string'||!a.questionId.trim()||a.questionId.length>200||ids.has(a.questionId)||typeof a.optionValue!=='string'||a.optionValue.length>32767)throw new api.MedicalApiError(0,'INVALID_RESPONSE');ids.add(a.questionId);return {questionId:a.questionId,optionValue:a.optionValue};});
  return {responseId:value.responseId,caseId,taskId,questionnaireVersionId:value.questionnaireVersionId,submittedAtUtc:value.submittedAtUtc,answers};
 }
 function definition(value,result){
  if(!value||['caseId','taskId','responseId','questionnaireVersionId'].some(k=>value[k]!==result[k]))throw new api.MedicalApiError(409,'VERSION_MISMATCH');
  const d=value.definitionSnapshot;
  if(!d||typeof d.title!=='string'||!d.title.trim()||!Array.isArray(d.questions)||!d.questions.length||d.questions.length>2000)throw new api.MedicalApiError(0,'INVALID_RESPONSE');
  const ids=new Set();
  for(const q of d.questions){
   if(!q||typeof q.questionId!=='string'||ids.has(q.questionId)||!q.questionId.trim()||typeof q.text!=='string'||!q.text.trim()||
    !['singleChoice','multiChoice','text','textarea','date','number'].includes(q.type??'singleChoice')||
    (q.options!==undefined&&(!Array.isArray(q.options)||q.options.some(o=>!o||typeof o.value!=='string'||typeof o.label!=='string')||new Set(q.options.map(o=>o.value)).size!==q.options.length)))throw new api.MedicalApiError(0,'INVALID_RESPONSE');
   ids.add(q.questionId);
  }
  if(result.answers.some(a=>!ids.has(a.questionId)))throw new api.MedicalApiError(409,'VERSION_MISMATCH');
  const values=Object.fromEntries(result.answers.map(a=>[a.questionId,a.optionValue]));
  const questions=d.questions.map(q=>{
   const raw=values[q.questionId],type=q.type??'singleChoice',w=q.enableWhen;
   const active=!w||(w.values??[w.value]).includes(values[w.questionId]);let answer;
   if(raw===undefined||raw==='')answer=active?'未填答':'不適用（條件未符合）';
   else if(type==='singleChoice'){
    answer=q.options?.find(o=>o.value===raw)?.label;if(answer===undefined)throw new api.MedicalApiError(409,'VERSION_MISMATCH');
   }else if(type==='multiChoice'){
    let selected;try{selected=JSON.parse(raw);}catch{throw new api.MedicalApiError(0,'INVALID_RESPONSE');}
    if(!Array.isArray(selected)||new Set(selected).size!==selected.length||selected.some(v=>!q.options?.some(o=>o.value===v)))throw new api.MedicalApiError(409,'VERSION_MISMATCH');
    answer=selected.length?selected.map(v=>q.options.find(o=>o.value===v).label).join('、'):'未填答';
   }else answer=raw;
   return {questionId:q.questionId,text:q.text,section:typeof q.section==='string'?q.section:'',answer,active};
  });
  return {title:d.title,version:typeof d.versionNumber==='string'?d.versionNumber:result.questionnaireVersionId,questions};
 }
 function createClient({cookieFetch}={}){
  async function get(caseId,taskId,role='PARENT',suffix=''){
   if(!api.uuid(caseId)||!api.uuid(taskId)||!['PARENT','TEACHER'].includes(role)||typeof cookieFetch!=='function')throw new api.MedicalApiError(400,'INVALID_INPUT');
   const response=await cookieFetch(`/api/cases/${caseId}/tasks/${taskId}/${role==='TEACHER'?'teacher':'parent'}-result${suffix}`,{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});
   const data=await api.readJson(response);if(response.status!==200||!response.headers.get('content-type')?.includes('application/json'))throw new api.MedicalApiError(0,'INVALID_RESPONSE');return data;
  }
  return Object.freeze({async read(caseId,taskId,role='PARENT'){return adapt(await get(caseId,taskId,role),caseId,taskId);},
   async readWithDefinition(caseId,taskId,role,versionId){
    const [raw,d]=await Promise.all([get(caseId,taskId,role),get(caseId,taskId,role,'/definition')]);
    const result=adapt(raw,caseId,taskId);
    if(versionId&&result.questionnaireVersionId!==versionId||raw.respondentRole&&raw.respondentRole!==role)throw new api.MedicalApiError(409,'VERSION_MISMATCH');
    return {...result,role,definition:definition(d,result),observation:typeof raw.observation==='string'?raw.observation:null};
   }});
 }
 function present(doc,value){const text=(id,v)=>{doc.getElementById(id).textContent=v;};
  text('response-name',value.definition?.title||'問卷原始填答');text('response-version',value.definition?.version||value.questionnaireVersionId);text('response-case-code',value.caseCode||value.caseId);text('response-case-name','未提供');text('response-role',value.role==='TEACHER'?'教師':'家長');text('response-submitted',new Date(value.submittedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'}));text('response-status','已提交');text('response-question-count',(value.definition?.questions.length??value.answers.length)+' 題');text('response-score-status','未提供計分');text('response-score-note','依歷史提交版本顯示原始答案；未提供計分及判讀。');text('response-observation',value.observation??'未提供');
  doc.getElementById('response-score-cards').replaceChildren();doc.getElementById('response-score-cards').hidden=true;
  const meta=doc.getElementById('response-score-meta');meta.replaceChildren();meta.hidden=false;
  for(const [label,v] of [['回應識別碼',value.responseId],['任務識別碼',value.taskId]]){const row=doc.createElement('div'),dt=doc.createElement('dt'),dd=doc.createElement('dd');dt.textContent=label;dd.textContent=v;row.append(dt,dd);meta.append(row);}
  const list=doc.getElementById('response-questions');list.replaceChildren();
  let section='';
  for(const a of value.definition?.questions??value.answers.map(a=>({...a,text:a.questionId,answer:a.optionValue}))){
   const li=doc.createElement('li');li.className='response-question';
   if(a.section&&a.section!==section){section=a.section;const heading=doc.createElement('h2');heading.textContent=section;li.append(heading);}
   const h=doc.createElement('h3');h.className='response-question-heading';h.textContent=a.text;
   const answer=doc.createElement('p');answer.className='response-question-text';answer.style.whiteSpace='pre-wrap';answer.style.overflowWrap='anywhere';answer.textContent=a.answer;li.append(h,answer);list.append(li);
  }
  doc.getElementById('response-demo-label').hidden=true;doc.getElementById('response-respondent-row').hidden=true;doc.getElementById('response-score-note').hidden=false;
  doc.querySelectorAll('.response-export button').forEach(b=>b.disabled=true);
 }
 return Object.freeze({adapt,definition,createClient,present});
});
