(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-case-edit-api.js"):root.MedicalCaseEditCandidate);if(common)module.exports=value;else root.MedicalCaseEditController=value;})(typeof window==="object"?window:globalThis,function(candidate){
 "use strict";
 function attach(doc,{client,getContext,today,enabled=false,events=doc}={}){
  if(!enabled)return {dispose(){}};
  const targets=[...new Set([events,doc.defaultView])];
  const form=doc.querySelector('#case-edit-form'),feedback=doc.querySelector('#case-edit-feedback'),loadFeedback=doc.querySelector('#case-edit-load-feedback'),submit=doc.querySelector('#edit-case-submit');
  const flow=candidate.createFlow({client,getContext,today});let disposed=false;
  const child=['childName','gender','birthDate','address'];
  const reload=doc.createElement('button');reload.type='button';reload.className='create-secondary-button';reload.textContent='重新載入個案';feedback.after(reload);
  const text=(message)=>{feedback.hidden=false;feedback.textContent=message;};
  function render(fill=false){if(disposed)return;const state=flow.snapshot();
   if(!state.dto)form.reset();
   form.hidden=!state.dto;loadFeedback.hidden=!!state.dto;
   loadFeedback.textContent=state.message||'正在載入個案…';
   const editable=state.phase==='ready';
   form.querySelectorAll('input,select,button').forEach(e=>{e.disabled=!(editable&&child.includes(e.id));});submit.disabled=!editable;
   reload.disabled=['saving','loading'].includes(state.phase);
   if(fill&&state.dto){const v=state.dto;doc.getElementById('caseId').value=v.caseCode;
    for(const id of ['childName','birthDate','address'])doc.getElementById(id).value=v[id]??'';
    doc.getElementById('nationalId').value=v.nationalId??'未提供';
    doc.getElementById('gender').value={MALE:'male',FEMALE:'female',UNKNOWN:'unspecified'}[v.sex];
    for(const id of ['contactName','phone','email'])doc.getElementById(id).value='未提供';doc.getElementById('relationship').value='';
    const status=doc.getElementById('status');if(![...status.options].some(o=>o.value===v.caseStatus)){const option=doc.createElement('option');option.value=v.caseStatus;option.textContent={NEW:'新建',TO_CONTACT:'待聯繫',APPOINTED:'已預約',WAITING_FORM:'待填表',FORM_COMPLETED:'表單已完成',COMPLETED:'已結案'}[v.caseStatus];status.append(option);}status.value=v.caseStatus;
    doc.getElementById('priority').value='';
    const hint=doc.getElementById('status-permission-hint');if(hint)hint.textContent='狀態及優先程度不在本次個案編輯欄位。';
    const note=form.querySelector('.create-required-note');note.textContent='僅更新兒童基本資料；聯絡人、個案狀態及優先程度分別管理。';
    for(const id of ['edit-back-link','edit-cancel-link'])doc.getElementById(id).href='case-detail.html?source=api&caseId='+encodeURIComponent(v.caseId);
   }
   for(const id of child){const error=doc.getElementById(id+'-error'),message=state.errors?.[id==='gender'?'sex':id];if(error){error.hidden=!message;error.textContent=message||'';}doc.getElementById(id).setAttribute('aria-invalid',String(!!message));}
   if(state.message)text(state.message);else if(state.errors)text('請確認欄位後再送出。');
   else if(state.phase==='ready')feedback.hidden=true;
  }
  async function load(){const pending=flow.load();render();await pending;render(true);}
  async function save(event){event.preventDefault();if(submit.disabled)return;
   const input=Object.fromEntries(child.map(id=>[id,doc.getElementById(id).value]));input.sex={male:'MALE',female:'FEMALE',unspecified:'UNKNOWN'}[input.gender];
   const pending=flow.save(input);render();await pending;render(flow.snapshot().phase==='saved');}
  function clear(){flow.clear();form.reset();render();}
  const onInput=e=>{flow.clearError(e.target.id==='gender'?'sex':e.target.id);render();};
  form.addEventListener('input',onInput);form.addEventListener('submit',save);reload.addEventListener('click',load);
  targets.forEach(target=>target.addEventListener('pagehide',clear));targets.forEach(target=>target.addEventListener('staff-permissions-changed',clear));targets.forEach(target=>target.addEventListener('medical-case-context-changed',clear));
  void load();return {reload:load,dispose(){clear();disposed=true;reload.remove();form.removeEventListener('input',onInput);form.removeEventListener('submit',save);targets.forEach(target=>target.removeEventListener('pagehide',clear));targets.forEach(target=>target.removeEventListener('staff-permissions-changed',clear));targets.forEach(target=>target.removeEventListener('medical-case-context-changed',clear));}};
 }
 return Object.freeze({attach});
});
