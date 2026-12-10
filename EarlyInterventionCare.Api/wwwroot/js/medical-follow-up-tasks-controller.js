(function(root,factory){const c=typeof module==="object"&&module.exports;const v=factory(c?require("./medical-case-operation-core.js"):root.MedicalCaseOperationCore,c?require("./medical-follow-up-tasks.js"):root.MedicalFollowUpTasks);if(c)module.exports=v;else root.MedicalFollowUpTasksController=v;})(typeof window==="object"?window:globalThis,function(core,api){
 "use strict";
 function attach(doc,{client,getContext,enabled=false,pageSize=20}={}){if(!enabled)return {dispose(){}};const $=id=>doc.getElementById(id),list=$('case-todo-list'),form=$('case-todo-form'),modal=$('case-todo-modal'),confirm=$('case-todo-confirm-modal'),feedback=$('case-todo-feedback');let selected=null,action=null,source=null,disposed=false;
  const ui=doc.defaultView.MedicalTrackingUi,pager=ui.pager($('case-todo-panel'),{label:'後續待辦',size:pageSize,load:page=>reload(page)});
  function button(text,fn,parent){const b=ui.node(doc,'button',text,'contact-secondary-button case-todo-action');b.type='button';b.addEventListener('click',fn);parent.append(b);return b;}
  const types={CONTACT:'聯絡',APPOINTMENT:'預約',FORM:'表單'},states={PENDING:'待處理',COMPLETED:'已完成',CANCELLED:'已取消'};
  const store=core.createStore({client,getContext,readPermission:api.readPermission,writePermission:api.writePermission,onChange:render,onSaved:detail=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-case-data-changed',{detail}))});
  const editable=s=>['ready','empty'].includes(s.phase)&&!['saving','conflict','confirmed','uncertain'].includes(s.writePhase)&&store.canWrite();
  function render(state=store.snapshot()){if(disposed)return;const busy=state.writePhase==='saving',write=editable(state);list.replaceChildren();
   for(const row of state.rows){
    const li=ui.node(doc,'li',undefined,'case-todo-item'),content=ui.node(doc,'div',undefined,'case-todo-content'),heading=ui.node(doc,'div',undefined,'case-todo-item-heading'),badge=ui.node(doc,'span',states[row.status],'case-todo-status');
    li.dataset.todoStatus=badge.dataset.todoStatus=row.status.toLowerCase();li.dataset.todoPriority=row.priority.toLowerCase();li.dataset.todoType=row.taskType.toLowerCase();li.tabIndex=-1;
    heading.append(ui.node(doc,'h3',row.taskName),badge);if(row.status==='PENDING'&&row.isOverdue)heading.append(ui.node(doc,'span','已逾期','case-todo-overdue'));
    const priority=row.priority==='HIGH'?ui.node(doc,'span','優先','case-todo-priority'):'一般';
    content.append(heading,ui.fields(doc,[['待辦類型',types[row.taskType]],['預計完成日期',ui.date(row.dueDate)],['優先程度',priority]],'case-todo-meta'));
    if(row.note)content.append(ui.node(doc,'p','備註：'+row.note,'case-todo-note'));li.append(content);
    if(row.status==='PENDING'){
     const actions=ui.node(doc,'div',undefined,'case-todo-actions');
     for(const [label,type]of [['完成','complete'],['編輯','update'],['取消','cancel']]){const b=button(label,()=>type==='update'?show(row):showConfirm(row,type),actions);b.disabled=!write;}li.append(actions);
    }list.append(li);
   }
   $('case-todo-empty').hidden=state.phase!=='empty'||state.page!==1;pager.update(state);
   const recoverable=store.canWrite()&&!busy&&['conflict','uncertain'].includes(state.writePhase);
   $('case-todo-add').disabled=!write;$('case-todo-save').disabled=!(write||recoverable);$('case-todo-confirm-save').disabled=!(write||recoverable);
   for(const id of ['caseTodoName','caseTodoType','caseTodoDueDate','caseTodoPriority','caseTodoNote']){$(id).disabled=busy||(id==='caseTodoType'&&!!source);const error=$(id+'-error');if(error){error.textContent=state.fields?.[id]||'';error.hidden=!error.textContent;}}
   const message=(state.writeMessage||'')+(['conflict','uncertain'].includes(state.writePhase)?'再次送出時會先確認並重新查詢，不會重送原操作。':'');feedback.hidden=!message;feedback.textContent=message;let notice=form.querySelector('[data-api-feedback]');if(!notice){notice=doc.createElement('p');notice.dataset.apiFeedback='';notice.setAttribute('role','status');form.append(notice);}notice.textContent=message;
   if([401,403,404].includes(state.status)||[401,403,404].includes(state.writeStatus)||state.phase==='idle'){modal.close();confirm.close();form.reset();}
  }
  function show(row){$('caseTodoType').disabled=false;source=row?.sourceContactRecordId??null;selected=row?.followUpTaskId||null;action=row?'update':'create';form.reset();if(row){$('caseTodoName').value=row.taskName;$('caseTodoType').value=row.taskType.toLowerCase();$('caseTodoDueDate').value=row.dueDate;$('caseTodoPriority').value=row.priority.toLowerCase();$('caseTodoNote').value=row.note||'';}$('caseTodoType').disabled=!!source;$('case-todo-modal-title').textContent=row?'編輯待辦':'新增待辦';modal.showModal();$('caseTodoName').focus();}
  function showConfirm(row,type){selected=row.followUpTaskId;action=type;$('case-todo-confirm-title').textContent=type==='complete'?'確認完成待辦':'確認取消待辦';$('case-todo-confirm-save').textContent=type==='complete'?'確認完成':'確認取消';$('case-todo-confirm-summary').textContent=row.taskName;confirm.showModal();}
  const fromContact=e=>{if(!editable(store.snapshot())||!core.uuid(e.detail?.contactRecordId))return;show(null);source=e.detail.contactRecordId;$('caseTodoType').value='contact';$('caseTodoType').disabled=true;};doc.addEventListener('medical-follow-up-source',fromContact);
  const add=()=>{if(!$('case-todo-add').disabled)show(null);};
  async function save(e){e.preventDefault();if($('case-todo-save').disabled)return;if(['conflict','uncertain'].includes(store.snapshot().writePhase)){await recover();return;}const input={taskName:$('caseTodoName').value,taskType:$('caseTodoType').value,dueDate:$('caseTodoDueDate').value,priority:$('caseTodoPriority').value,note:$('caseTodoNote').value,sourceContactRecordId:source};const state=await store.mutate(action,selected,input);if(state.lastConfirmed){modal.close();form.reset();}}
  const terminal=async()=>{if($('case-todo-confirm-save').disabled)return;if(['conflict','uncertain'].includes(store.snapshot().writePhase)){await recover();return;}const state=await store.mutate(action,selected);if(state.lastConfirmed)confirm.close();};const close=()=>modal.close(),closeConfirm=()=>confirm.close();
  async function reload(page=1){modal.close();confirm.close();form.reset();selected=null;action=null;source=null;store.clear();return store.load(page);}
  async function recover(){if(!doc.defaultView.confirm('將關閉待辦視窗並重新查詢最新資料，取代尚未儲存的輸入。本次不會重送修改，請確認後再操作。是否繼續？'))return;await reload();}
  $('case-todo-add').addEventListener('click',add);const input=e=>store.clearField(e.target.id);form.addEventListener('input',input);form.addEventListener('submit',save);$('case-todo-confirm-save').addEventListener('click',terminal);const closers=['case-todo-close','case-todo-dismiss'],confirmClosers=['case-todo-confirm-close','case-todo-confirm-dismiss'];closers.forEach(id=>$(id).addEventListener('click',close));confirmClosers.forEach(id=>$(id).addEventListener('click',closeConfirm));
  const clear=()=>{store.clear();selected=null;action=null;source=null;form.reset();render();},unbind=core.lifecycle(doc,clear);void store.load();return {reload:()=>reload(),dispose(){clear();disposed=true;doc.removeEventListener('medical-follow-up-source',fromContact);unbind();pager.dispose();$('case-todo-add').removeEventListener('click',add);form.removeEventListener('input',input);form.removeEventListener('submit',save);$('case-todo-confirm-save').removeEventListener('click',terminal);closers.forEach(id=>$(id).removeEventListener('click',close));confirmClosers.forEach(id=>$(id).removeEventListener('click',closeConfirm));}};
 }
 return Object.freeze({attach});
});
