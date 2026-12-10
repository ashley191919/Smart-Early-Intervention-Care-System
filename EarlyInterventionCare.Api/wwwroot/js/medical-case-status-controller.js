(function(root,factory){const c=typeof module==="object"&&module.exports;const v=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore,c?require("./medical-case-status.js"):root.MedicalCaseStatus);if(c)module.exports=v;else root.MedicalCaseStatusController=v;})(typeof window==="object"?window:globalThis,function(core,api){
 "use strict";
 function attach(container,{client,getContext,enabled=false,pageSize=10}={}){if(!enabled)return {dispose(){}};const doc=container.ownerDocument;let disposed=false;
  const node=(tag,text,cls)=>{const e=doc.createElement(tag);if(text!==undefined)e.textContent=text;if(cls)e.className=cls;return e;};
  const panel=node('section',undefined,'tracking-status-history');panel.setAttribute('aria-label','個案狀態管理');panel.append(node('h3','個案狀態異動紀錄'));const current=node('p'),list=node('ol');panel.append(current,list);container.append(panel);
  const ui=doc.defaultView.MedicalTrackingUi,pager=ui.pager(panel,{label:'狀態歷程',size:pageSize,load:page=>store.load(page)});
  const store=core.createStore({client,getContext,readPermission:api.readPermission,onChange:render});
  function render(state=store.snapshot()){if(disposed)return;const row=state.rows[0],ready=state.phase==='ready';current.textContent=ready?'目前狀態：'+api.labels[row.status]:state.message||'正在載入狀態…';list.replaceChildren();
   if(row)for(const h of row.history.items){const li=node('li',new Date(h.changedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'})+' · '+api.labels[h.oldStatus]+' → '+api.labels[h.newStatus]+' · '+h.triggerSource+(h.reason===null?'':' · '+h.reason));li.style.overflowWrap='anywhere';list.append(li);}
   if(ready&&!row.history.totalCount)list.append(node('li','目前尚無狀態異動紀錄。'));
   pager.update(state,{count:row?.history.items.length??0,totalCount:row?.history.totalCount});
  }
  const clear=()=>{store.clear();render();},unbind=core.lifecycle(doc,clear);void store.load();return {reload:()=>store.load(),dispose(){clear();disposed=true;unbind();pager.dispose();panel.remove();}};
 }
 return Object.freeze({attach});
});
