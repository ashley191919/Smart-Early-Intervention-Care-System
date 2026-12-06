(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-api.js"):root.MedicalApi);if(common)module.exports=value;else root.MedicalQuestionnaireAssignment=value;})(typeof window==="object"?window:globalThis,function(api){
 "use strict";
 function versions(value){if(!Array.isArray(value))throw new api.MedicalApiError(0,'INVALID_RESPONSE');const ids=new Set();return value.flatMap(q=>{
  if(!api.uuid(q?.questionnaireId)||typeof q.title!=='string'||!q.title.trim()||typeof q.questionnaireCode!=='string'||!Array.isArray(q.versions))throw new api.MedicalApiError(0,'INVALID_RESPONSE');
  return q.versions.map(v=>{if(!api.uuid(v?.questionnaireVersionId)||ids.has(v.questionnaireVersionId)||!['PARENT','TEACHER'].includes(v.respondentRole)||v.versionStatus!=='PUBLISHED'||typeof v.versionNumber!=='string'||!v.versionNumber.trim())throw new api.MedicalApiError(0,'INVALID_RESPONSE');ids.add(v.questionnaireVersionId);return {questionnaireId:q.questionnaireId,title:q.title,questionnaireCode:q.questionnaireCode,...v};});});}
 function createClient({cookieFetch}={}){
  async function request(caseId,suffix,body){if(!api.uuid(caseId)||typeof cookieFetch!=='function')throw new api.MedicalApiError(400,'INVALID_INPUT');const response=await cookieFetch(`/api/cases/${caseId}/${suffix}`,{method:body?'POST':'GET',headers:{Accept:'application/json',...(body?{'Content-Type':'application/json'}:{})},...(body?{body:JSON.stringify(body)}:{}),cache:'no-store',redirect:'error'});const data=await api.readJson(response);if(response.status!==(body?201:200))throw new api.MedicalApiError(0,'INVALID_RESPONSE');return data;}
  return Object.freeze({async versions(id){return versions(await request(id,'questionnaire-versions'));},async tasks(id){const rows=await request(id,'tasks');if(!Array.isArray(rows))throw new api.MedicalApiError(0,'INVALID_RESPONSE');const result=rows.map(v=>api.taskDto(v,id));if(new Set(result.map(v=>v.taskId)).size!==result.length)throw new api.MedicalApiError(0,'INVALID_RESPONSE');return result;},
   async assign(id,version,round,required){if(!api.uuid(version?.questionnaireVersionId)||!['PARENT','TEACHER'].includes(version.respondentRole)||!Number.isInteger(round)||round<1||round>2147483647||typeof required!=='boolean')throw new api.MedicalApiError(400,'INVALID_INPUT');
    const body={questionnaireVersionId:version.questionnaireVersionId,respondentRole:version.respondentRole,assignmentRound:round,isRequired:required};let value;
    try{value=await request(id,'tasks',body);}catch(e){if(!e.status||e.status>=500)e.outcomeUnknown=true;throw e;}
    if(!api.uuid(value?.taskId)||value.caseId!==id||value.taskStatus!=='PENDING'||Object.keys(body).some(k=>value[k]!==body[k])){const error=new api.MedicalApiError(0,'INVALID_RESPONSE');error.outcomeUnknown=true;throw error;}return value;
   }});
 }
 function mount(form,{caseId,getUser,client,events=form.ownerDocument}={}){
  const doc=form.ownerDocument;let phase='idle',version=0,items=[],busy=false,locked=false,disposed=false;
  const fieldset=form.querySelector('fieldset'),feedback=doc.getElementById('assign-feedback'),round=doc.getElementById('assignmentDeadline');
  const oldButton=doc.getElementById('assign-confirm'),button=oldButton.cloneNode(true);button.removeAttribute('data-staff-permission');button.removeAttribute('data-permission-hint');oldButton.replaceWith(button);
  const hint=doc.getElementById('assign-permission-hint');hint.textContent='';
  doc.querySelectorAll('.assign-case-grid dd').forEach((e,i)=>e.textContent=i===1?caseId:'未提供');doc.querySelector('.assign-case-summary')?.removeAttribute('data-case-status');doc.querySelectorAll('.assign-demo-note').forEach(e=>e.hidden=true);
  const legend=fieldset.querySelector('legend');fieldset.replaceChildren();if(legend)fieldset.append(legend);
  round.type='number';round.min='1';round.max='2147483647';round.value='1';round.required=true;round.removeAttribute('maxLength');
  doc.getElementById('assign-deadline-title').textContent='指派輪次';doc.getElementById('assign-deadline-hint').textContent='輪次須至少為 1；此欄位不是教師授權期限。';
  doc.getElementById('assign-invitation-demo').hidden=true;
  const result=doc.createElement('ul');result.className='assign-feedback';result.setAttribute('aria-live','polite');feedback.after(result);
  const reload=doc.createElement('button');reload.type='button';reload.className='assign-secondary-button';reload.textContent='重新載入版本與任務';feedback.after(reload);
  const userKey=()=>{const u=getUser();return u?.role==='CASE_MANAGER'?u.userId+':'+u.role:null;};let scope=null;
  const message=text=>{feedback.hidden=false;feedback.textContent=text;};
  function enable(){const allowed=phase==='ready'&&!busy&&!locked&&!!userKey();button.disabled=!allowed;round.disabled=busy||!allowed;fieldset.querySelectorAll('input').forEach(i=>i.disabled=busy||!allowed);reload.disabled=busy;}
  async function load(){if(busy)return;const current=++version;scope=userKey();phase='loading';locked=false;items=[];fieldset.replaceChildren();result.replaceChildren();enable();message('正在載入可指派版本及任務…');if(!scope){phase='error';enable();message('請以個管師身分登入後操作。');return;}
   try{const [available,tasks]=await Promise.all([client.versions(caseId),client.tasks(caseId)]);if(disposed||current!==version||scope!==userKey())return;items=available;
    for(const item of items){const article=doc.createElement('article');article.className='assign-form-row';const label=doc.createElement('label'),check=doc.createElement('input');check.type='checkbox';check.dataset.version=item.questionnaireVersionId;label.append(check,doc.createTextNode(item.title+'／'+(item.respondentRole==='PARENT'?'家長':'教師')+'／'+item.versionNumber));const requiredLabel=doc.createElement('label'),required=doc.createElement('input');required.type='checkbox';required.checked=true;required.dataset.required=item.questionnaireVersionId;requiredLabel.append(required,doc.createTextNode('必填'));article.append(label,requiredLabel);fieldset.append(article);}
    for(const task of tasks){const li=doc.createElement('li');li.textContent=task.questionnaireTitle+'／'+task.respondentRole+'／第 '+task.assignmentRound+' 輪／'+task.taskId;result.append(li);}phase='ready';message(items.length?'請選擇問卷版本、輪次及必要性。':'目前沒有可指派版本。');enable();
   }catch(e){if(current===version){phase='error';message(({401:'登入已逾時。',403:'您沒有指派權限。',404:'此個案目前未提供可指派版本。',503:'指派服務暫時無法使用。'})[e.status]||'無法載入有效版本與任務。');enable();}}
  }
  async function submit(e){e.preventDefault();if(button.disabled||busy)return;const selected=items.filter(v=>fieldset.querySelector('[data-version="'+v.questionnaireVersionId+'"]').checked),n=Number(round.value);if(!selected.length||!Number.isInteger(n)||n<1||n>2147483647){message('請選擇版本並輸入至少為 1 的輪次。');return;}busy=true;enable();const current=version,k=scope;let complete=0;
   try{for(const item of selected){const required=fieldset.querySelector('[data-required="'+item.questionnaireVersionId+'"]').checked;const task=await client.assign(caseId,item,n,required);if(disposed||current!==version||k!==userKey())return;complete++;const li=doc.createElement('li');li.textContent='已指派：'+item.title+'／'+task.respondentRole+'／taskId：'+task.taskId;result.append(li);}
    locked=true;message('已成功指派 '+complete+' 份任務；請重新載入核對。');
   }catch(error){if(current===version){locked=true;message('已確認 '+complete+' 份；'+(({400:'指派欄位不合法。',401:'登入已逾時。',403:'您沒有指派權限。',404:'個案或版本不存在。',409:'同案、問卷、角色及輪次已有任務（ASSIGNMENT_EXISTS），請重新載入核對。'})[error.status]||'結果無法確認，請查核任務，勿重複送出。'));}}
   finally{busy=false;if(!disposed)enable();}
  }
  function clear(){version++;scope=null;phase='idle';locked=true;fieldset.replaceChildren();result.replaceChildren();message('請重新確認身分與個案，再載入指派資料。');enable();}
  form.addEventListener('submit',submit);reload.addEventListener('click',load);events.addEventListener('staff-authenticated',load);events.addEventListener('staff-permissions-changed',clear);doc.defaultView.addEventListener('pagehide',clear);void load();
  return {dispose(){clear();disposed=true;form.removeEventListener('submit',submit);reload.removeEventListener('click',load);events.removeEventListener('staff-authenticated',load);events.removeEventListener('staff-permissions-changed',clear);doc.defaultView.removeEventListener('pagehide',clear);reload.remove();result.remove();}};
 }
 return Object.freeze({versions,createClient,mount});
});
