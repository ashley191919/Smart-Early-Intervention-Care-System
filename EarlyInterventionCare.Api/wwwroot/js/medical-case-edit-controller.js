(function(root,factory){
 const common=typeof module==='object'&&module.exports;
 const value=factory(common?require('./medical-case-edit-save.js'):root.MedicalCaseEditSave);
 if(common)module.exports=value;else root.MedicalCaseEditController=value;
})(typeof window==='object'?window:globalThis,function(editor){
 'use strict';
 function attach(doc,{client,getContext,today,enabled=false}={}){
  if(!enabled)return {dispose(){}};
  const win=doc.defaultView,form=doc.getElementById('case-edit-form'),submit=doc.getElementById('edit-case-submit'),
   feedback=doc.getElementById('case-edit-feedback'),loadFeedback=doc.getElementById('case-edit-load-feedback'),select=doc.getElementById('status');
  let disposed=false,contactBusy=false,contactBlocked=false;
  const contactSave=doc.createElement('button');contactSave.type='button';contactSave.className='create-secondary-button';contactSave.textContent='儲存主要聯絡人';doc.getElementById('relationship').parentElement.append(contactSave);
  doc.getElementById('contact-section-title').parentElement.querySelector('p:last-child').textContent='關係可獨立修改；共用聯絡資料與已綁定帳號的 Email／電話須依權限及驗證流程辦理。';
  const child=['childName','gender','birthDate','address'];
  const statusClient=win.MedicalCaseStatus.createClient({enabled:true,cookieFetch:(...args)=>win.StaffAuth.cookieFetch(...args)});
  const flow=editor.createFlow({client,statusClient,getContext,today,onChange:()=>render()});
  function render(fill=false){
   if(disposed)return;const state=flow.snapshot(),v=state.dto,ready=state.phase==='ready';
   form.hidden=!v;loadFeedback.hidden=!!v;loadFeedback.textContent=state.message||'正在載入個案…';
   if(!v){form.reset();return;}
   for(const id of child)doc.getElementById(id).disabled=!ready||v.sensitiveAvailable===false||contactBusy;
   submit.disabled=!ready||contactBusy;
   for(const id of ['caseId','nationalId','contactName','relationship','phone','email','priority'])doc.getElementById(id).disabled=true;
   doc.getElementById('caseId').value=v.caseCode;doc.getElementById('nationalId').value=v.nationalId??'未提供';
   if(fill)for(const id of ['contactName','phone','email'])doc.getElementById(id).value=v.primaryContact?.[id]??'未提供';
   const relationship=doc.getElementById('relationship');
   if(fill||!relationship.options.length){relationship.replaceChildren();for(const [key,label]of Object.entries({FATHER:'父親',MOTHER:'母親',GRANDPARENT:'祖父母',RELATIVE:'其他親屬',GUARDIAN:'監護人',CAREGIVER:'照顧者',OTHER:'其他'}))relationship.append(new win.Option(label,key));relationship.value=v.contact?.relationship||'';}
   relationship.disabled=!ready||contactBusy||!v.contact;
   contactSave.disabled=!ready||contactBusy||contactBlocked||!v.contact;
   for(const [id,key]of [['contactName','displayName'],['phone','phone'],['email','email']]){
    const field=doc.getElementById(id);field.disabled=!ready||contactBusy||!v.sensitiveAvailable||!v.contact||(id!=='contactName'&&!v.identityEditable);
    if(fill&&v.sensitiveAvailable)field.value=v.contact?.[key]??'';
   }
   doc.getElementById('priority').value='';
   if(fill&&state.values){for(const id of ['childName','birthDate','address'])doc.getElementById(id).value=state.values[id]??'';doc.getElementById('gender').value={MALE:'male',FEMALE:'female',UNKNOWN:'unspecified'}[state.values.sex];}
   const current=v.caseStatus,target=win.MedicalCaseStatus.targets[current],selected=fill?state.values?.caseStatus:select.value;
   select.replaceChildren(new win.Option(win.MedicalCaseStatus.labels[current],current));
   if(state.canStatus&&target)select.append(new win.Option(win.MedicalCaseStatus.labels[target],target));
   if(state.recovery&&selected&&win.MedicalCaseStatus.labels[selected]&&![...select.options].some(o=>o.value===selected)){
    const pending=new win.Option(win.MedicalCaseStatus.labels[selected]+'（原選擇，待確認）',selected);pending.disabled=true;select.append(pending);
   }
   select.value=[...select.options].some(o=>o.value===selected)?selected:current;
   select.disabled=!ready||state.recovery||!state.canStatus||!target;
   doc.getElementById('status-help').textContent='顯示分類：'+win.MedicalCases.filterLabels[win.MedicalCases.category(current)]+'；目前正式狀態：'+win.MedicalCaseStatus.labels[current]+'。';
   doc.getElementById('status-permission-hint').textContent=!state.canStatus?'您沒有修改個案狀態的權限。':current==='WAITING_FORM'?'待填表須由問卷完成流程自動轉態，無法人工修改。':!target?'目前沒有可執行的人工轉態。':'';
   for(const id of ['edit-back-link','edit-cancel-link'])doc.getElementById(id).href='case-detail.html?source=api&caseId='+encodeURIComponent(v.caseId);
   for(const id of [...child,'status']){const message=state.errors?.[id==='gender'?'sex':id],error=doc.getElementById(id+'-error');if(error){error.hidden=!message;error.textContent=message||'';}doc.getElementById(id).setAttribute('aria-invalid',String(!!message));}
   feedback.hidden=!state.message&&v.sensitiveAvailable!==false;feedback.textContent=state.message||(v.sensitiveAvailable===false?'無法取得完整資料，基本資料欄位暫停編輯；仍可修改聯絡人關係及有權限的個案狀態。':'');
  }
  async function save(event){
   event.preventDefault();if(submit.disabled)return;
   if(flow.snapshot().recovery){
    if(!win.confirm('將重新查詢最新個案資料，並取代目前尚未儲存的欄位內容。已成功的修改不會再次送出。是否繼續？'))return;
    await flow.recover();render(true);return;
   }
   const input=Object.fromEntries(child.map(id=>[id,doc.getElementById(id).value]));input.sex={male:'MALE',female:'FEMALE',unspecified:'UNKNOWN'}[input.gender];input.caseStatus=select.value;
   if(input.address===''&&flow.snapshot().dto.address){if(!win.confirm('確定清除既有個案地址？'))return;input.clearAddress=true;}
   await flow.save(input);render(true);
  }
  const saveContact=async()=>{
   const state=flow.snapshot(),dto=state.dto;if(contactSave.disabled||!dto)return;
   const input={caseRevision:dto.revision,guardianRevision:dto.contact.revision,relationship:doc.getElementById('relationship').value};
   for(const [id,key]of [['contactName','displayName'],['phone','phone'],['email','email']]){const field=doc.getElementById(id);if(!field.disabled&&field.value!==(dto.contact[key]??''))input[key]=field.value;}
   const drafts=Object.fromEntries([...child,'status'].map(id=>[id,doc.getElementById(id).value]));
   const contextKey=JSON.stringify(getContext());contactBusy=true;render();
   try{await client.savePrimaryContact(dto.caseId,input);if(disposed||contextKey!==JSON.stringify(getContext()))return;await flow.load();render(true);if(flow.snapshot().dto?.sensitiveAvailable)for(const id of child)doc.getElementById(id).value=drafts[id];if([...select.options].some(o=>o.value===drafts.status))select.value=drafts.status;feedback.hidden=false;feedback.textContent='主要聯絡人已儲存，已重新查詢最新資料。';}
   catch(error){if(disposed||contextKey!==JSON.stringify(getContext()))return;contactBlocked=error.status!==400;feedback.hidden=false;feedback.textContent=error.message+' 請重新載入確認；共用聯絡資料或已綁定帳號的 Email／電話須使用獨立變更流程。';}
   finally{contactBusy=false;if(!disposed){const message=feedback.textContent;render();feedback.hidden=false;feedback.textContent=message;}}
  };
  contactSave.addEventListener('click',saveContact);
  const clear=()=>{contactBlocked=false;flow.clear();form.reset();render();};
  form.addEventListener('submit',save);win.addEventListener('pagehide',clear);doc.addEventListener('medical-case-context-changed',clear);
  void flow.load().then(()=>render(true));
  return {confirmBasicSave:flow.confirmBasicSave,exitMessage:flow.exitMessage,dispose(){disposed=true;contactSave.remove();flow.clear();form.reset();form.hidden=true;form.removeEventListener('submit',save);win.removeEventListener('pagehide',clear);doc.removeEventListener('medical-case-context-changed',clear);}};
 }
 return Object.freeze({attach});
});
