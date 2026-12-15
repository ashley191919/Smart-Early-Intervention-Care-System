(function(root,factory){const c=typeof module==="object"&&module.exports;const value=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore,c?require("./medical-appointments.js"):root.MedicalAppointments);if(c)module.exports=value;else root.MedicalAppointmentsController=value;})(typeof window==="object"?window:globalThis,function(core,api){
 "use strict";
 function attach(doc,{client,getContext,enabled=false,pageSize=20}={}){if(!enabled)return {dispose(){}};
  const $=id=>doc.getElementById(id),panel=$('detail-appointment-panel'),form=$('appointment-form'),modal=$('appointment-modal'),confirm=$('appointment-cancel-modal'),feedback=$('appointment-feedback');let editing=null,disposed=false;
  const ui=doc.defaultView.MedicalTrackingUi,pager=ui.pager(panel,{label:'預約紀錄',size:pageSize,load:page=>reload(page)});
  const currentSummary=ui.node(doc,'p','有效預約：正在載入…');currentSummary.setAttribute('role','status');panel.prepend(currentSummary);let summaryEpoch=0;
  const progress=doc.querySelector('[data-tracking-appointment-progress]');
  const setProgress=text=>{if(progress)progress.textContent=text;};
  async function loadSummary(){const c=getContext(),e=++summaryEpoch;
   if(!client.current||!c?.permissions?.includes(api.readPermission)){currentSummary.textContent='有效預約：無查閱權限';setProgress('無查閱權限');return;}
   currentSummary.textContent='有效預約：正在載入…';setProgress('載入中…');
   try{const x=await client.current(c.caseId);if(!disposed&&e===summaryEpoch&&JSON.stringify(c)===JSON.stringify(getContext())){
    setProgress(x?'已預約':'目前無有效預約');
    currentSummary.textContent=x?'有效預約：'+ui.date(x.assessmentDate)+' '+x.assessmentTime+' · '+({INITIAL:'初次評估',FOLLOW_UP:'追蹤評估',OTHER:'其他',EARLY_INTERVENTION:'早療評估'}[x.assessmentType]):'目前沒有有效預約';
   }}catch(error){if(!disposed&&e===summaryEpoch&&JSON.stringify(c)===JSON.stringify(getContext())){setProgress(error.status===403?'無查閱權限':error.status===401?'請重新登入':'查詢失敗，請重試');currentSummary.textContent='無法取得有效預約摘要，請重新查詢';}}
  }
  doc.addEventListener('medical-case-data-changed',loadSummary);void loadSummary();
  $('appointment-inactive-note').textContent='此預約已取消，紀錄與異動歷程仍保留。';$('appointment-history-title').textContent='預約歷程';$('appointment-history-list').setAttribute('aria-label','預約異動歷程');$('appointment-cancel-description').textContent='取消後保留預約及歷程，不會刪除紀錄。';
  const types={INITIAL:'初次評估',FOLLOW_UP:'追蹤評估',OTHER:'其他',EARLY_INTERVENTION:'早療評估'},inputs=['assessmentDate','assessmentTime','assessmentType','appointmentNote'];
  const store=core.createStore({client,getContext,readPermission:api.readPermission,writePermission:api.writePermission,onChange:render,onSaved:detail=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-case-data-changed',{detail}))});
  function render(state=store.snapshot()){if(disposed)return;const active=state.rows.find(r=>r.status==='SCHEDULED'),current=active||state.rows[0],busy=state.writePhase==='saving',lock=['saving','conflict','uncertain','confirmed'].includes(state.writePhase),ready=['ready','empty'].includes(state.phase),write=ready&&store.canWrite()&&!lock,recoverable=store.canWrite()&&!busy&&['conflict','uncertain'].includes(state.writePhase);
   $('add-appointment').hidden=!!active;$('edit-appointment').hidden=!active;$('cancel-appointment').hidden=!active;['add-appointment','edit-appointment','cancel-appointment'].forEach(id=>$(id).disabled=!write);
   $('appointment-save').disabled=!(write||recoverable);$('appointment-cancel-confirm').disabled=!(write||recoverable);inputs.forEach(id=>$(id).disabled=busy);
   $('appointment-info').hidden=!current;$('appointment-empty').hidden=!!current||state.phase!=='empty'||state.page!==1;$('appointment-inactive-note').hidden=!current||current.status!=='CANCELLED';
   for(const [id,value]of [['appointment-date',current?.assessmentDate],['appointment-time',current?.assessmentTime],['appointment-type',types[current?.assessmentType]],['appointment-note',current?.note]]){$(id).textContent=id==='appointment-date'?ui.date(value):value||'未提供';if(id==='appointment-date'&&value)$(id).setAttribute('datetime',value);else $(id).removeAttribute('datetime');}
   const badge=$('appointment-info').querySelector('.detail-tracking-badge');
   if(badge){badge.textContent=current?.status==='SCHEDULED'?'已預約':'已取消';badge.classList.toggle('is-neutral',current?.status==='CANCELLED');}
   $('appointment-note').style.overflowWrap='anywhere';
   const history=$('appointment-history-list');history.replaceChildren();
   const snapshotText=x=>ui.date(x.assessmentDate)+' '+x.assessmentTime+'｜'+types[x.assessmentType]+'｜'+(x.status==='SCHEDULED'?'已預約':'已取消');
   const changes=state.rows.flatMap(row=>row.history).sort((a,b)=>b.changedAtUtc.localeCompare(a.changedAtUtc)||b.revision-a.revision);
   for(const h of changes){const li=ui.node(doc,'li',undefined,'appointment-history-item'),time=ui.node(doc,'time','操作時間：'+ui.timestamp(h.changedAtUtc));time.setAttribute('datetime',h.changedAtUtc);
    li.append(ui.node(doc,'h4',{CREATED:'新增預約',UPDATED:'修改預約',CANCELLED:'取消預約'}[h.changeType]),time,ui.node(doc,'p','評估：'+snapshotText(h.after)),ui.node(doc,'p','備註：'+(h.after.note||'—')));
    if(h.before)li.append(ui.node(doc,'p','修改前：'+snapshotText(h.before)+'；備註：'+(h.before.note||'—')));history.append(li);
   }
   $('appointment-history-empty').hidden=!!history.children.length;pager.update(state);
   const message=(state.writeMessage||'')+(['conflict','uncertain'].includes(state.writePhase)?'再次送出時會先確認並重新查詢，不會重送原操作。':'');feedback.hidden=!message;feedback.textContent=message;
   let notice=form.querySelector('[data-api-feedback]');if(!notice){notice=doc.createElement('p');notice.dataset.apiFeedback='';notice.setAttribute('role','status');form.append(notice);}notice.textContent=message;
   for(const id of inputs){const e=$(id+'-error');if(e){e.textContent=state.fields?.[id]||'';e.hidden=!e.textContent;}}
   if([401,403,404].includes(state.status)||[401,403,404].includes(state.writeStatus)||state.phase==='idle'){form.reset();modal.close();confirm.close();}
  }
  const active=()=>store.snapshot().rows.find(r=>r.status==='SCHEDULED');
  function show(update){const row=update?active():null;if((update&&!row)||!store.canWrite())return;editing=row?.appointmentId||null;form.reset();if(row){$('assessmentDate').value=row.assessmentDate;$('assessmentTime').value=row.assessmentTime;$('assessmentType').value=({INITIAL:'initial',FOLLOW_UP:'follow-up',OTHER:'other',EARLY_INTERVENTION:'early-intervention'}[row.assessmentType]);$('appointmentNote').value=row.note||'';}$('appointment-modal-title').textContent=row?'編輯預約':'新增預約';render();modal.showModal();$('assessmentDate').focus();}
  async function save(e){e.preventDefault();if($('appointment-save').disabled)return;if(['conflict','uncertain'].includes(store.snapshot().writePhase)){await recover();return;}const input={assessmentDate:$('assessmentDate').value,assessmentTime:$('assessmentTime').value,assessmentType:$('assessmentType').value,note:$('appointmentNote').value};const state=await store.mutate(editing?'update':'create',editing,input);if(state.lastConfirmed){modal.close();form.reset();}}
  const add=()=>show(false),edit=()=>show(true),cancel=()=>{if(!active())return;$('appointment-cancel-summary').textContent=active().assessmentDate+' '+active().assessmentTime;confirm.showModal();};
  const cancelSave=async()=>{if($('appointment-cancel-confirm').disabled)return;if(['conflict','uncertain'].includes(store.snapshot().writePhase)){await recover();return;}const row=active();if(row){const state=await store.mutate('cancel',row.appointmentId);if(state.lastConfirmed)confirm.close();}};
  async function reload(page=1){void loadSummary();modal.close();confirm.close();form.reset();editing=null;store.clear();return store.load(page);}
  async function recover(){if(!doc.defaultView.confirm('將關閉預約視窗並重新查詢最新資料，取代尚未儲存的輸入。本次不會重送修改，請確認後再操作。是否繼續？'))return;await reload();}
  const close=()=>modal.close(),closeConfirm=()=>confirm.close();const input=e=>store.clearField(e.target.id);form.addEventListener('input',input);form.addEventListener('submit',save);$('add-appointment').addEventListener('click',add);$('edit-appointment').addEventListener('click',edit);$('cancel-appointment').addEventListener('click',cancel);$('appointment-cancel-confirm').addEventListener('click',cancelSave);
  const closers=['appointment-modal-close','appointment-modal-dismiss'],confirmClosers=['appointment-cancel-close','appointment-cancel-dismiss'];closers.forEach(id=>$(id).addEventListener('click',close));confirmClosers.forEach(id=>$(id).addEventListener('click',closeConfirm));
  const clear=()=>{summaryEpoch++;setProgress('未提供');currentSummary.textContent='有效預約：未提供';store.clear();editing=null;form.reset();render();},unbind=core.lifecycle(doc,clear);void store.load();
  return {reload:()=>reload(),dispose(){clear();disposed=true;currentSummary.remove();doc.removeEventListener('medical-case-data-changed',loadSummary);unbind();pager.dispose();form.removeEventListener('input',input);form.removeEventListener('submit',save);$('add-appointment').removeEventListener('click',add);$('edit-appointment').removeEventListener('click',edit);$('cancel-appointment').removeEventListener('click',cancel);$('appointment-cancel-confirm').removeEventListener('click',cancelSave);closers.forEach(id=>$(id).removeEventListener('click',close));confirmClosers.forEach(id=>$(id).removeEventListener('click',closeConfirm));}};
 }
 return Object.freeze({attach});
});
