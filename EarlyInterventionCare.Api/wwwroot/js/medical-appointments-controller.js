(function(root,factory){const c=typeof module==="object"&&module.exports;const value=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore,c?require("./medical-appointments.js"):root.MedicalAppointments);if(c)module.exports=value;else root.MedicalAppointmentsController=value;})(typeof window==="object"?window:globalThis,function(core,api){
 "use strict";
 function attach(doc,{client,getContext,enabled=false,pageSize=20}={}){if(!enabled)return {dispose(){}};
  const $=id=>doc.getElementById(id),panel=$('detail-appointment-panel'),form=$('appointment-form'),modal=$('appointment-modal'),confirm=$('appointment-cancel-modal'),feedback=$('appointment-feedback');let editing=null,disposed=false;
  const controls=doc.createElement('div');controls.className='parent-binding-actions';panel.append(controls);
  function button(text,fn){const b=doc.createElement('button');b.type='button';b.className='contact-secondary-button';b.textContent=text;b.addEventListener('click',fn);controls.append(b);return b;}
  const previous=button('上一頁',()=>store.load(store.snapshot().page-1)),next=button('下一頁',()=>store.load(store.snapshot().page+1)),reload=button('重新載入預約',()=>{modal.close();confirm.close();form.reset();editing=null;return store.load(store.snapshot().page);});
  const count=doc.createElement('p');controls.before(count);$('appointment-history-title').textContent='預約歷程';$('appointment-history-list').setAttribute('aria-label','預約異動歷程');$('appointment-cancel-description').textContent='取消後保留預約及歷程，不會刪除紀錄。';
  const types={INITIAL:'初次評估',FOLLOW_UP:'追蹤評估',OTHER:'其他',EARLY_INTERVENTION:'早療評估'},inputs=['assessmentDate','assessmentTime','assessmentType','appointmentNote'];
  const store=core.createStore({client,getContext,readPermission:api.readPermission,writePermission:api.writePermission,onChange:render,onSaved:detail=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-case-data-changed',{detail}))});
  function render(state=store.snapshot()){if(disposed)return;const active=state.rows.find(r=>r.status==='SCHEDULED'),current=active||state.rows[0],busy=state.writePhase==='saving',lock=['saving','conflict','uncertain','confirmed'].includes(state.writePhase),ready=['ready','empty'].includes(state.phase),write=ready&&store.canWrite()&&!lock;
   $('add-appointment').hidden=!!active;$('edit-appointment').hidden=!active;$('cancel-appointment').hidden=!active;['add-appointment','edit-appointment','cancel-appointment'].forEach(id=>$(id).disabled=!write);
   $('appointment-save').disabled=!write;$('appointment-cancel-confirm').disabled=!write;inputs.forEach(id=>$(id).disabled=busy);
   $('appointment-info').hidden=!current;$('appointment-empty').hidden=!!current;$('appointment-inactive-note').hidden=!current||current.status!=='CANCELLED';
   for(const [id,value]of [['appointment-date',current?.assessmentDate],['appointment-time',current?.assessmentTime],['appointment-type',types[current?.assessmentType]],['appointment-note',current?.note]]){$(id).textContent=value||'未提供';$(id).removeAttribute('datetime');}
   const badge=$('appointment-info').querySelector('.detail-tracking-badge');
   if(badge){badge.textContent=current?.status==='SCHEDULED'?'已預約':'已取消';badge.classList.toggle('is-neutral',current?.status==='CANCELLED');}
   $('appointment-note').style.overflowWrap='anywhere';
   const history=$('appointment-history-list');history.replaceChildren();for(const row of state.rows)for(const h of row.history){const li=doc.createElement('li');li.textContent=new Date(h.changedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'})+' · '+({CREATED:'新增',UPDATED:'修改',CANCELLED:'取消'}[h.changeType])+' · '+h.after.assessmentDate+' '+h.after.assessmentTime+' · v'+h.revision;history.append(li);}
   $('appointment-history-empty').hidden=!!history.children.length;count.textContent=state.phase==='loading'?'正在載入預約…':state.phase==='error'?state.message:`第 ${state.page} 頁，${state.rows.length} 筆預約`;
   previous.disabled=busy||state.phase==='loading'||state.page<=1;next.disabled=busy||state.phase!=='ready'||state.rows.length<pageSize;reload.disabled=busy||state.phase==='loading';
   feedback.hidden=!state.writeMessage;feedback.textContent=state.writeMessage||'';
   let notice=form.querySelector('[data-api-feedback]');if(!notice){notice=doc.createElement('p');notice.dataset.apiFeedback='';notice.setAttribute('role','status');form.append(notice);}notice.textContent=state.writeMessage||'';
   for(const id of inputs){const e=$(id+'-error');if(e){e.textContent=state.fields?.[id]||'';e.hidden=!e.textContent;}}
   if([401,403,404].includes(state.status)||[401,403,404].includes(state.writeStatus)||state.phase==='idle'){form.reset();modal.close();confirm.close();}
  }
  const active=()=>store.snapshot().rows.find(r=>r.status==='SCHEDULED');
  function show(update){const row=update?active():null;if((update&&!row)||!store.canWrite())return;editing=row?.appointmentId||null;form.reset();if(row){$('assessmentDate').value=row.assessmentDate;$('assessmentTime').value=row.assessmentTime;$('assessmentType').value=({INITIAL:'initial',FOLLOW_UP:'follow-up',OTHER:'other',EARLY_INTERVENTION:'early-intervention'}[row.assessmentType]);$('appointmentNote').value=row.note||'';}$('appointment-modal-title').textContent=row?'編輯預約':'新增預約';render();modal.showModal();$('assessmentDate').focus();}
  async function save(e){e.preventDefault();if($('appointment-save').disabled)return;const input={assessmentDate:$('assessmentDate').value,assessmentTime:$('assessmentTime').value,assessmentType:$('assessmentType').value,note:$('appointmentNote').value};const state=await store.mutate(editing?'update':'create',editing,input);if(state.lastConfirmed){modal.close();form.reset();}}
  const add=()=>show(false),edit=()=>show(true),cancel=()=>{if(!active())return;$('appointment-cancel-summary').textContent=active().assessmentDate+' '+active().assessmentTime;confirm.showModal();};
  const cancelSave=async()=>{if($('appointment-cancel-confirm').disabled)return;const row=active();if(row){const state=await store.mutate('cancel',row.appointmentId);if(state.lastConfirmed)confirm.close();}};
  const close=()=>modal.close(),closeConfirm=()=>confirm.close();const input=e=>store.clearField(e.target.id);form.addEventListener('input',input);form.addEventListener('submit',save);$('add-appointment').addEventListener('click',add);$('edit-appointment').addEventListener('click',edit);$('cancel-appointment').addEventListener('click',cancel);$('appointment-cancel-confirm').addEventListener('click',cancelSave);
  const closers=['appointment-modal-close','appointment-modal-dismiss'],confirmClosers=['appointment-cancel-close','appointment-cancel-dismiss'];closers.forEach(id=>$(id).addEventListener('click',close));confirmClosers.forEach(id=>$(id).addEventListener('click',closeConfirm));
  const clear=()=>{store.clear();editing=null;form.reset();render();},unbind=core.lifecycle(doc,clear);void store.load();
  return {reload:()=>store.load(),dispose(){clear();disposed=true;unbind();controls.remove();count.remove();form.removeEventListener('input',input);form.removeEventListener('submit',save);$('add-appointment').removeEventListener('click',add);$('edit-appointment').removeEventListener('click',edit);$('cancel-appointment').removeEventListener('click',cancel);$('appointment-cancel-confirm').removeEventListener('click',cancelSave);closers.forEach(id=>$(id).removeEventListener('click',close));confirmClosers.forEach(id=>$(id).removeEventListener('click',closeConfirm));}};
 }
 return Object.freeze({attach});
});
