(function(root,factory){const c=typeof module==="object"&&module.exports;const v=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore,c?require("./medical-case-status.js"):root.MedicalCaseStatus);if(c)module.exports=v;else root.MedicalCaseStatusController=v;})(typeof window==="object"?window:globalThis,function(core,api){
 "use strict";
 function attach(container,{client,getContext,enabled=false,pageSize=10}={}){if(!enabled)return {dispose(){}};const doc=container.ownerDocument;let disposed=false;
  const node=(tag,text,cls)=>{const e=doc.createElement(tag);if(text!==undefined)e.textContent=text;if(cls)e.className=cls;return e;};
  const panel=node('section',undefined,'panel');panel.setAttribute('aria-label','個案狀態管理');panel.append(node('h2','個案狀態異動紀錄'));const current=node('p'),feedback=node('p');feedback.setAttribute('role','status');const list=node('ol'),controls=node('div',undefined,'parent-binding-actions');panel.append(current,feedback,list,controls);container.append(panel);
  function button(text,fn){const b=node('button',text,'contact-secondary-button');b.type='button';b.addEventListener('click',fn);controls.append(b);return b;}
  const previous=button('上一頁',()=>store.load(store.snapshot().page-1)),next=button('下一頁',()=>store.load(store.snapshot().page+1)),reload=button('重新載入狀態',()=>store.load(store.snapshot().page));
  const store=core.createStore({client,getContext,readPermission:api.readPermission,writePermission:api.writePermission,onChange:render,onSaved:detail=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-case-data-changed',{detail}))});
  function render(state=store.snapshot()){if(disposed)return;const row=state.rows[0],ready=state.phase==='ready';current.textContent=ready?'目前狀態：'+api.labels[row.status]:state.message||'正在載入狀態…';list.replaceChildren();
   if(row)for(const h of row.history.items){const li=node('li',new Date(h.changedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'})+' · '+api.labels[h.oldStatus]+' → '+api.labels[h.newStatus]+' · '+h.triggerSource+(h.reason===null?'':' · '+h.reason));li.style.overflowWrap='anywhere';list.append(li);}
   feedback.textContent='';previous.disabled=!ready||state.page<=1;next.disabled=!ready||state.page*pageSize>=(row?.history.totalCount||0);reload.disabled=state.phase==='loading';
  }
  const clear=()=>{store.clear();render();},unbind=core.lifecycle(doc,clear);void store.load();return {reload:()=>store.load(),dispose(){clear();disposed=true;unbind();panel.remove();}};
 }
 return Object.freeze({attach});
});
