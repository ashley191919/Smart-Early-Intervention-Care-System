(function(root,factory){
 const common=typeof module==='object'&&module.exports;
 const value=factory(common?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore,
  common?require('./medical-case-status.js'):root.MedicalCaseStatus,
  common?require('./medical-case-model.js'):root.MedicalCases);
 if(common)module.exports=value;else root.MedicalCaseEditStatusController=value;
})(typeof window==='object'?window:globalThis,function(core,api,model){
 'use strict';
 function attach(doc,{client,getContext,enabled=false,onBusy=()=>{},onSaved=()=>{}}={}){
  if(!enabled)return {dispose(){}};
  const form=doc.getElementById('case-status-form'),select=doc.getElementById('status'),reason=doc.getElementById('case-status-reason'),
   save=doc.getElementById('case-status-save'),reload=doc.getElementById('case-status-reload'),
   feedback=doc.getElementById('case-status-feedback'),hint=doc.getElementById('status-permission-hint'),help=doc.getElementById('status-help');
  let disposed=false,basicBusy=false,lastBusy=false;
  // Role restriction matches the medical detail page; permissions remain server enforced.
  const context=()=>{const c=getContext();return c?{...c,permissions:c.role==='CASE_MANAGER'?c.permissions:(c.permissions||[]).filter(p=>p!==api.writePermission)}:null;};
  const store=core.createStore({client,getContext:context,readPermission:api.readPermission,writePermission:api.writePermission,
   onChange:render,onSaved:detail=>{reason.value='';onSaved(detail);}});
  function render(state){
   if(disposed)return;
   const busy=state.writePhase==='saving',ready=state.phase==='ready',row=state.rows[0],target=api.targets[row?.status];
   const previous=select.value;select.replaceChildren();
   function option(value,label){const o=doc.createElement('option');o.value=value;o.textContent=label;select.append(o);}
   if(row){option(row.status,api.labels[row.status]);if(target&&store.canWrite())option(target,api.labels[target]);select.value=[row.status,target].includes(previous)?previous:row.status;}
   else option('','無法取得狀態');
   const blocked=basicBusy||busy||!ready||!target||!store.canWrite()||['uncertain','conflict','confirmed'].includes(state.writePhase);
   select.disabled=reason.disabled=blocked;save.disabled=blocked||select.value===row?.status;
   reload.disabled=basicBusy||busy||state.phase==='loading';
   help.textContent=row?'顯示分類：'+model.filterLabels[model.category(row.status)]+'；目前正式狀態：'+api.labels[row.status]+'。':'顯示分類與正式流程狀態分開管理。';
   hint.textContent=!ready?(state.message||'正在載入狀態…'):!store.canWrite()?'您沒有修改個案狀態的權限。':target?'選擇允許的下一個狀態，使用「更新狀態」單獨儲存。':row.status==='WAITING_FORM'?'待填表須由問卷完成流程自動轉態，無法人工修改。':'目前沒有可執行的人工轉態。';
   feedback.textContent=state.writeMessage||'';
   if([401,403,404].includes(state.status)||[401,403,404].includes(state.writeStatus))reason.value='';
   if(busy!==lastBusy){lastBusy=busy;onBusy(busy);}
  }
  const change=()=>render(store.snapshot());
  const submit=async event=>{event.preventDefault();if(save.disabled)return;const row=store.snapshot().rows[0];await store.mutate('update',row.caseId,{newStatus:select.value,reason:reason.value||null});};
  // Explicit read is required after conflict/unknown result. Never retry a PATCH automatically.
  const load=()=>{if(basicBusy||lastBusy)return;store.clear();return store.load();};
  const clear=()=>{store.clear();reason.value='';render(store.snapshot());};
  const unbind=core.lifecycle(doc,clear);
  select.addEventListener('change',change);form.addEventListener('submit',submit);reload.addEventListener('click',load);
  void store.load();
  return {reload:load,setBasicBusy(value){if(basicBusy!==value){basicBusy=value;render(store.snapshot());}},
   dispose(){clear();disposed=true;unbind();select.removeEventListener('change',change);form.removeEventListener('submit',submit);reload.removeEventListener('click',load);}};
 }
 return Object.freeze({attach});
});
