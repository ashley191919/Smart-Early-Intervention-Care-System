(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-contact-records-api.js"):root.MedicalContactRecordsCandidate);if(common)module.exports=value;else root.MedicalContactRecordsController=value;})(typeof window==="object"?window:globalThis,function(candidate){
 "use strict";
 function attach(doc,{client,getContext,enabled=false,events=doc,pageSize=20}={}){
  if(!enabled)return {dispose(){}};
  const eventTargets=[...new Set([events,doc.defaultView])];
  const flow=candidate.createFlow({client,getContext,pageSize}),list=doc.querySelector('#detail-contact-timeline'),form=doc.querySelector('#contact-form'),modal=doc.querySelector('#contact-modal'),open=doc.querySelector('#add-contact-record'),feedback=doc.querySelector('#contact-success'),submit=form.querySelector('[type=submit]');
  const summary=doc.querySelector('#detail-contact-summary');
  if(summary){summary.removeAttribute('data-contact-status');const value=summary.querySelector('dd');if(value)value.textContent='未提供';}
  const controls=doc.createElement('div');controls.className='parent-binding-actions';list.after(controls);
  const button=text=>{const b=doc.createElement('button');b.type='button';b.className='contact-secondary-button';b.textContent=text;controls.append(b);return b;};
  const previous=button('上一頁'),next=button('下一頁'),reload=button('重新載入');const count=doc.createElement('p');count.setAttribute('role','status');controls.before(count);let disposed=false;
  const ids=['contactDate','contactTime','contactMethod','contactTarget','contactResult','contactNote'];
  const methods={PHONE:'電話',SMS:'簡訊',OTHER:'其他'},targets={PRIMARY_CONTACT:'主要聯絡人',OTHER_FAMILY:'其他家屬'},results={CONTACTED:'已聯絡',NO_ANSWER:'未接',NEEDS_FOLLOW_UP:'需再次聯絡'};
  function render(){if(disposed)return;const state=flow.snapshot(),busy=state.writePhase==='saving';
   if([401,403,404].includes(state.status)||[401,403,404].includes(state.writeStatus)){form.reset();modal.close();}
   list.replaceChildren();list.setAttribute('aria-label','聯絡紀錄');list.setAttribute('aria-busy',String(state.phase==='loading'));
   for(const r of state.rows){const item=doc.createElement('li');item.className='detail-contact-item';
    const h=doc.createElement('h3');h.textContent=r.contactDate+' '+r.contactTime;
    const meta=doc.createElement('p');meta.textContent=[methods[r.contactMethod],targets[r.contactTarget],results[r.contactResult]].join(' · ');
    const note=doc.createElement('p');note.className='detail-contact-note';note.textContent=r.note;item.append(h,meta,note);if(['NO_ANSWER','NEEDS_FOLLOW_UP'].includes(r.contactResult)&&getContext()?.permissions?.includes('case.follow_up_task.write')){
     const b=doc.createElement('button');b.type='button';b.className='contact-secondary-button';b.textContent='建立聯絡待辦';
     b.addEventListener('click',()=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-follow-up-source',{detail:{contactRecordId:r.contactRecordId}})));item.append(b);
    }list.append(item);}
   count.textContent=state.phase==='loading'?'正在載入聯絡紀錄…':state.phase==='empty'?'目前沒有聯絡紀錄。':state.phase==='error'?state.message:`第 ${state.page} 頁，${state.rows.length} 筆紀錄`;
   previous.disabled=busy||state.phase==='loading'||state.page<=1;next.disabled=busy||state.phase!=='ready'||state.rows.length<pageSize;reload.disabled=busy||state.phase==='loading';
   open.disabled=(Array.isArray(getContext()?.permissions)&&!getContext().permissions.includes('case.contact_record.create'))||!['CASE_MANAGER','MEDICAL_STAFF'].includes(getContext()?.role)||busy||state.writePhase==='uncertain'||['idle','loading','error'].includes(state.phase);
   submit.disabled=busy||['saved','uncertain'].includes(state.writePhase)||open.disabled;
   ids.forEach(id=>{const e=doc.getElementById(id);e.disabled=busy;const error=doc.getElementById(id+'-error'),message=state.errors?.[id];if(error){error.hidden=!message;error.textContent=message||'';}e.setAttribute('aria-invalid',String(!!message));});
   doc.getElementById('contactNote-count').textContent=doc.getElementById('contactNote').value.length+' / 500';
   feedback.hidden=!state.writeMessage;feedback.textContent=state.writeMessage||'';
   let notice=form.querySelector('[data-contact-api-feedback]');if(!notice){notice=doc.createElement('p');notice.dataset.contactApiFeedback='';notice.setAttribute('role','status');form.append(notice);}notice.textContent=state.writeMessage||(state.errors?'請確認欄位內容。':'');
  }
  async function load(page){const pending=flow.load(page);render();await pending;render();}
  function show(){if(open.disabled||!flow.newRecord())return;form.reset();render();modal.showModal();doc.getElementById('contactDate').focus();}
  const close=()=>{modal.close();open.focus();};
  async function save(e){e.preventDefault();if(submit.disabled)return;const input=Object.fromEntries(ids.map(id=>[id,doc.getElementById(id).value]));input.note=input.contactNote;
   const pending=flow.create(input);render();await pending;render();if(flow.snapshot().writePhase==='saved'){modal.close();form.reset();open.focus();}}
  function clear(){flow.clear();form.reset();modal.close();render();}
  const onPrevious=()=>void load(flow.snapshot().page-1),onNext=()=>void load(flow.snapshot().page+1),onReload=()=>void load(flow.snapshot().page);
  const onInput=e=>{flow.clearError(e.target.id);render();};
  form.addEventListener('submit',save);form.addEventListener('input',onInput);open.addEventListener('click',show);previous.addEventListener('click',onPrevious);next.addEventListener('click',onNext);reload.addEventListener('click',onReload);
  const closers=['contact-modal-close','contact-modal-cancel'].map(id=>doc.getElementById(id));closers.forEach(b=>b.addEventListener('click',close));
  eventTargets.forEach(target=>target.addEventListener('pagehide',clear));eventTargets.forEach(target=>target.addEventListener('staff-permissions-changed',clear));eventTargets.forEach(target=>target.addEventListener('medical-case-context-changed',clear));
  void load(1);return {reload:()=>load(1),dispose(){clear();disposed=true;controls.remove();count.remove();form.removeEventListener('submit',save);form.removeEventListener('input',onInput);open.removeEventListener('click',show);previous.removeEventListener('click',onPrevious);next.removeEventListener('click',onNext);reload.removeEventListener('click',onReload);closers.forEach(b=>b.removeEventListener('click',close));eventTargets.forEach(target=>target.removeEventListener('pagehide',clear));eventTargets.forEach(target=>target.removeEventListener('staff-permissions-changed',clear));eventTargets.forEach(target=>target.removeEventListener('medical-case-context-changed',clear));}};
 }
 return Object.freeze({attach});
});
