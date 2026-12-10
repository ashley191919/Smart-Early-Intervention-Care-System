(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-case-edit-api.js"):root.MedicalCaseEditCandidate);if(common)module.exports=value;else root.MedicalCaseEditController=value;})(typeof window==="object"?window:globalThis,function(candidate){
 "use strict";
 function attach(doc,{client,getContext,today,enabled=false,events=doc}={}){
  if(!enabled)return {dispose(){}};
  const targets=[...new Set([events,doc.defaultView])];
  const form=doc.querySelector('#case-edit-form'),feedback=doc.querySelector('#case-edit-feedback'),loadFeedback=doc.querySelector('#case-edit-load-feedback'),submit=doc.querySelector('#edit-case-submit');
  const flow=candidate.createFlow({client,getContext,today});let disposed=false;
  let statusBusy=false,statusConfirmed=false,basicConfirmed=false,statusController,basicPhase='idle';
  const child=['childName','gender','birthDate','address'];
  const reload=doc.createElement('button');reload.type='button';reload.className='create-secondary-button';reload.textContent='重新載入個案';feedback.after(reload);
  const text=(message)=>{feedback.hidden=false;feedback.textContent=message;};
  function render(fill=false){if(disposed)return;const state=flow.snapshot();basicPhase=state.phase;
   if(!state.dto)form.reset();
   form.hidden=!state.dto;loadFeedback.hidden=!!state.dto;
   loadFeedback.textContent=state.message||'正在載入個案…';
   const editable=state.phase==='ready'&&!statusBusy;
   form.querySelectorAll('input,select,button').forEach(e=>{if(!e.closest('[data-edit-status]'))e.disabled=!(editable&&child.includes(e.id));});submit.disabled=!editable;
   statusController?.setBasicBusy(['saving','loading'].includes(state.phase));
   reload.disabled=statusBusy||['saving','loading'].includes(state.phase);
   if(fill&&state.dto){const v=state.dto;doc.getElementById('caseId').value=v.caseCode;
    for(const id of ['childName','birthDate','address'])doc.getElementById(id).value=v[id]??'';
    doc.getElementById('nationalId').value=v.nationalId??'未提供';
    doc.getElementById('gender').value={MALE:'male',FEMALE:'female',UNKNOWN:'unspecified'}[v.sex];
    const contact=v.primaryContact;
    for(const id of ['contactName','phone','email'])doc.getElementById(id).value=contact?.[id]??'未提供';
    const relationship=doc.getElementById('relationship');relationship.replaceChildren();
    const option=doc.createElement('option');option.value='';option.textContent=contact?.relationship??'未提供';relationship.append(option);
    doc.getElementById('priority').value='';
    for(const id of ['edit-back-link','edit-cancel-link'])doc.getElementById(id).href='case-detail.html?source=api&caseId='+encodeURIComponent(v.caseId);
   }
   for(const id of child){const error=doc.getElementById(id+'-error'),message=state.errors?.[id==='gender'?'sex':id];if(error){error.hidden=!message;error.textContent=message||'';}doc.getElementById(id).setAttribute('aria-invalid',String(!!message));}
   if(state.message)text(state.message);else if(state.errors)text('請確認欄位後再送出。');
   else if(state.phase==='ready')feedback.hidden=true;
  }
  statusController=doc.defaultView.MedicalCaseEditStatusController.attach(doc,{
   enabled:true,getContext,client:doc.defaultView.MedicalCaseStatus.createClient({enabled:true,cookieFetch:(...args)=>doc.defaultView.StaffAuth.cookieFetch(...args)}),
   onBusy(value){statusBusy=value;render();},onSaved(){statusConfirmed=true;flow.statusChanged();render();}
  });
  async function load(){const pending=flow.load();render();await pending;render(true);}
  async function save(event){event.preventDefault();if(submit.disabled)return;
   const input=Object.fromEntries(child.map(id=>[id,doc.getElementById(id).value]));input.sex={male:'MALE',female:'FEMALE',unspecified:'UNKNOWN'}[input.gender];
   basicConfirmed=false;const pending=flow.save(input);render();await pending;render(flow.snapshot().phase==='saved');if(flow.snapshot().phase==='saved')void statusController.reload();}
  function clear(){flow.clear();form.reset();render();}
  const onInput=e=>{flow.clearError(e.target.id==='gender'?'sex':e.target.id);render();};
  form.addEventListener('input',onInput);form.addEventListener('submit',save);reload.addEventListener('click',load);
  targets.forEach(target=>target.addEventListener('pagehide',clear));targets.forEach(target=>target.addEventListener('staff-permissions-changed',clear));targets.forEach(target=>target.addEventListener('medical-case-context-changed',clear));
  void load();return {reload:load,confirmBasicSave(){basicConfirmed=true;},exitMessage(){
   if(statusBusy)return (basicPhase==='saved'?'基本資料已儲存；':'')+'狀態修改結果無法確認。請重新登入並查詢，勿重複送出。';
   if(basicPhase==='saving')return basicConfirmed?'基本資料已儲存，但重新查詢失敗。請重新登入並查詢確認。':'基本資料儲存結果無法確認。請重新登入並查詢，勿重複送出。';
   if(statusConfirmed)return '個案狀態已儲存，但重新查詢失敗。請重新登入並查詢確認。';
   return '目前無法確認操作權限，請重新登入後再查詢個案。';
  },dispose(){clear();disposed=true;statusController.dispose();reload.remove();form.removeEventListener('input',onInput);form.removeEventListener('submit',save);targets.forEach(target=>target.removeEventListener('pagehide',clear));targets.forEach(target=>target.removeEventListener('staff-permissions-changed',clear));targets.forEach(target=>target.removeEventListener('medical-case-context-changed',clear));}};
 }
 return Object.freeze({attach});
});
