(function (root, factory) {const view=factory();if(typeof module==='object'&&module.exports)module.exports=view;else root.MedicalTaskView=view;})(typeof window==='undefined'?globalThis:window,function(){
 'use strict';
 function mount(container,summary,retry,doc=container.ownerDocument,options={}){
  const win=doc.defaultView,node=(tag,text,cls)=>{const e=doc.createElement(tag);if(text!==undefined)e.textContent=String(text);if(cls)e.className=cls;return e;};
  let latest=null,downloads=[],disposed=false,intent=null,opener=null,historyOpen=false;
  const getContext=options.getContext||(()=>{const user=win.StaffAuth?.getCurrentUser();return user?{...user,caseId:latest?.caseId,sessionKey:user.userId}:null;});
  const client=win.MedicalAssessmentRounds.createClient({apiClient:win.MedicalApi.createClient(),cookieFetch:(...args)=>win.StaffAuth.cookieFetch(...args)});
  const actions=win.MedicalFormRecordsActions.createFlow({client,getContext,getState:()=>latest,reload:retry,onChange:()=>{if(latest)render(latest);}});
  const modal=node('dialog',undefined,'contact-modal records-action-modal');modal.id='form-records-action-modal';modal.setAttribute('aria-labelledby','records-action-title');
  const card=node('div',undefined,'contact-modal-card'),heading=node('h2'),description=node('p'),reasonField=node('div',undefined,'contact-field'),reason=node('textarea'),reasonLabel=node('label','取消原因（必填，最多 500 字）'),error=node('p'),footer=node('div',undefined,'contact-modal-actions');
  heading.id='records-action-title';description.className='records-action-description';reason.id='records-cancel-reason';reason.rows=4;reason.maxLength=500;reasonLabel.htmlFor=reason.id;reason.setAttribute('aria-label','取消原因');reasonField.append(reasonLabel,reason);error.setAttribute('role','status');
  const button=(text,fn,parent,cls='contact-secondary-button')=>{const b=node('button',text,cls);b.type='button';b.addEventListener('click',fn);parent.append(b);return b;};
  const dismiss=button('取消',closeModal,footer),accept=button('確認',submitIntent,footer,'primary-button');card.append(heading,description,reasonField,error,footer);modal.append(card);doc.body.append(modal);
  function closeModal(){if(['saving','checking'].includes(actions.snapshot().phase))return;modal.close();intent=null;reason.value='';description.textContent='';(opener?.isConnected?opener:container.querySelector('h2'))?.focus();}
  const escape=event=>{event.preventDefault();closeModal();};modal.addEventListener('cancel',escape);
  function open(action,task,event){
   if(!actions.allowed(action,task))return;intent={action,task};opener=event.currentTarget;reason.value='';error.textContent='';reasonField.hidden=action!=='cancel';
   heading.textContent={confirm:'確認本輪指派',reopen:'重開當輪指派',next:'建立下一輪評估',cancel:'取消問卷指派'}[action];
   const current=latest.completion.currentRound;
   description.textContent=action==='confirm'?'請確認本輪指派範圍：'+latest.rows.filter(row=>row.round===current.assignmentRound&&row.status!=='CANCELLED').map(row=>row.title+'（'+row.role+'、'+(row.task.isRequired?'必要問卷':'非必要問卷')+'）').join('、')+'。確認後須先重開當輪，才能調整指派。':action==='cancel'?task.questionnaireTitle+'：取消後保留任務與取消紀錄，已提交結果不會刪除。':action==='next'?'將建立下一輪評估；既有輪次、取消紀錄與已提交結果均會保留。':'重開後可調整當輪指派，完成調整後需再次確認指派。';
   modal.showModal();(action==='cancel'?reason:dismiss).focus();
  }
  async function submitIntent(){
   if(!intent||accept.disabled)return;const operation=intent;
   if(operation.action==='cancel'&&(!reason.value.trim()||reason.value.trim().length>500)){error.textContent='請填寫取消原因（最多 500 字）。';reason.focus();return;}
   await actions.run(operation.action,{task:operation.task,reason:reason.value});if(disposed)return;modal.close();reason.value='';intent=null;(opener?.isConnected?opener:container.querySelector('h2'))?.focus();
  }
  function disposeDownloads(){downloads.forEach(download=>download.dispose());downloads=[];}
  function notice(parent,message,failed){const p=node('p',message,'records-read-note');p.setAttribute('role','status');parent.append(p);if(failed)button('重試',()=>retry(),parent);}
  function render(state){
   if(disposed)return;latest=state;disposeDownloads();container.replaceChildren();
   const operation=actions.snapshot(),busy=['saving','checking'].includes(operation.phase),current=state.completionPhase==='ready'?state.completion?.currentRound:null;
   accept.disabled=dismiss.disabled=busy;container.setAttribute('aria-busy',String(busy||state.phase==='loading'||state.completionPhase==='loading'));
   summary.textContent=current?`${current.requiredSubmittedCount} / ${current.requiredTaskCount}`:state.completionPhase==='loading'?'載入中…':'未提供';
   const panel=node('section',undefined,'panel medical-form-records'),header=node('div',undefined,'panel-heading detail-forms-heading'),copy=node('div'),title=node('h2','表單紀錄');title.tabIndex=-1;
   copy.append(title,node('p','表單填寫狀態與個案處理狀態分開顯示；已完成表單可查看結果。'));header.append(copy);
   if(options.assignLink&&getContext()?.role==='CASE_MANAGER'&&getContext()?.permissions?.includes('form.assign')){if(!options.assignLink.querySelector('svg')){const svg=doc.createElementNS('http://www.w3.org/2000/svg','svg'),use=doc.createElementNS('http://www.w3.org/2000/svg','use');svg.setAttribute('aria-hidden','true');use.setAttribute('href','#icon-plus');svg.append(use);options.assignLink.prepend(svg);}header.append(options.assignLink);}
   panel.append(header);container.append(panel);
   const round=node('section',undefined,'records-round');round.setAttribute('aria-label','目前評估輪次');const info=node('dl',undefined,'records-round-info');
   const fields=[['目前評估輪次',current?.assignmentRound?'第 '+current.assignmentRound+' 輪':'未提供'],['當輪指派狀態',current?current.assignmentsConfirmedAtUtc?'已確認指派':'尚未確認指派':'未提供'],['必要問卷完成度',current?`${current.requiredSubmittedCount} / ${current.requiredTaskCount}`:'未提供']];
   for(const [label,value]of fields){const field=node('div');field.append(node('dt',label),node('dd',value));info.append(field);}round.append(info);
   const controls=node('div',undefined,'records-round-actions');for(const [action,label]of [['confirm','確認指派'],['reopen','重開當輪'],['next','建立下一輪']])if(actions.allowed(action))button(label,event=>open(action,null,event),controls);round.append(controls);panel.append(round);
   if(current&&['FORM_COMPLETED','COMPLETED'].includes(current.caseStatus))panel.append(node('p','依目前個案狀態，輪次管理已鎖定。','records-read-note'));
   if(state.completionPhase==='error')notice(panel,state.completionError?.message||'無法讀取當輪資料。',true);
   if(operation.message){const feedback=node('div',undefined,'records-action-feedback');feedback.setAttribute('role','status');feedback.append(node('p',operation.message));if(operation.phase==='check')button('重試查詢',()=>actions.refresh(),feedback);panel.append(feedback);}
   if(state.phase!=='ready'){
    if(state.phase==='empty'){const empty=node('div',undefined,'detail-empty');empty.append(node('h3','目前尚未指派任何表單'),node('p','為此個案選擇需要填寫的評估表單。'));panel.append(empty);}
    else notice(panel,state.error?.message||'正在載入表單紀錄…',state.phase==='error');
   }else{
    const wrap=node('div',undefined,'records-table-wrap'),table=node('table',undefined,'detail-forms-table medical-api-task-table'),head=node('thead'),tr=node('tr'),body=node('tbody');table.append(node('caption','個案表單、填答對象、狀態、日期及操作','sr-only'));
    const columns=['表單','填答者','表單狀態','指派日期','完成日期','操作'];for(const label of columns){const th=node('th',label);th.scope='col';tr.append(th);}head.append(tr);
    for(const row of state.rows){
     const item=node('tr',undefined,'detail-form-record');item.dataset.taskId=row.taskId;item.dataset.formStatus=row.status;
     const cells=columns.map(label=>{const td=node('td');td.dataset.label=label;item.append(td);return td;});
     cells[0].append(node('span',row.title,'records-form-title'),node('small','版本 '+row.version+' · 第 '+row.round+' 輪 · '+(row.task.isRequired?'必要問卷':'非必要問卷'),'records-form-meta'));cells[1].textContent=row.role;
     cells[2].append(node('span',{PENDING:'待填寫',IN_PROGRESS:'填寫中',SUBMITTED:'已完成',CANCELLED:'已取消'}[row.status],'detail-form-badge records-status-'+row.status.toLowerCase()));
     const assigned=node('time',row.assignedDate);assigned.dateTime=row.createdAtUtc;cells[3].append(assigned);
     if(row.status==='SUBMITTED'){const completed=node('time',row.completedDate);completed.dateTime=row.submittedAtUtc;cells[4].append(completed);}else cells[4].textContent='—';
     const actionsCell=node('div',undefined,'records-row-actions');cells[5].append(actionsCell);
     if(row.status==='SUBMITTED'&&win.StaffAuth.hasPermission('questionnaire.result.read')){const result=node('a','查看結果 →','text-button');result.href='response-detail.html?source=api&caseId='+encodeURIComponent(row.caseId)+'&taskId='+encodeURIComponent(row.taskId);result.setAttribute('aria-label','查看 '+row.title+'（'+row.role+'）填答結果');actionsCell.append(result);}
     if(row.status==='SUBMITTED'&&win.StaffAuth.hasPermission('form.export')){
      const download=button('下載 Excel',()=>{},actionsCell,'text-button'),note=node('p',undefined,'records-download-note');note.setAttribute('role','status');actionsCell.append(note);const user=win.StaffAuth.getCurrentUser();
      downloads.push(win.MedicalExcelDownload.attach(doc,{enabled:true,button:download,note,client:win.MedicalExcelDownload.createClient({enabled:true,cookieFetch:(...args)=>win.StaffAuth.cookieFetch(...args)}),getContext:()=>({caseId:row.caseId,taskId:row.taskId,taskStatus:row.status,exportAllowed:win.StaffAuth.getCurrentUser()===user&&win.StaffAuth.hasPermission('form.export'),sessionKey:getContext()?.sessionKey||user.userId})}));
     }
     if(actions.allowed('cancel',row.task))button('取消問卷',event=>open('cancel',row.task,event),actionsCell,'text-button');if(!actionsCell.children.length)actionsCell.textContent='—';
     if(row.status==='CANCELLED'){const audit=node('details',undefined,'records-cancel-details');audit.append(node('summary','取消紀錄'),node('p','取消時間：'+(row.cancelledAtUtc?new Date(row.cancelledAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'}):'未提供')+'；原因：'+(row.cancellationReason??'未提供')),node('p','取消者識別碼：'+(row.cancelledByUserId??'未提供')));cells[0].append(audit);}
     body.append(item);
    }table.append(head,body);wrap.append(table);panel.append(wrap);
   }
   const history=node('details',undefined,'records-history-stats');history.open=historyOpen;history.append(node('summary','跨輪次歷史統計'));history.addEventListener('toggle',()=>{historyOpen=history.open;});
   if(state.completionPhase==='ready'){const c=state.completion,dl=node('dl',undefined,'records-history-grid');for(const [label,value]of [['全部輪次任務',c.totalTaskCount],['必要問卷',c.requiredTaskCount],['必要已提交',c.requiredSubmittedCount],['必要待填',c.requiredPendingCount],['必要填寫中',c.requiredInProgressCount]]){const field=node('div');field.append(node('dt',label),node('dd',value));dl.append(field);}history.append(dl,node('p','以上為跨輪次服務統計，不作為當輪完成判定或個案結案依據。'));}
   else history.append(node('p','未提供跨輪次統計。'));panel.append(history);
  }
  const clear=()=>{actions.clear();intent=null;reason.value='';description.textContent='';modal.close();};
  doc.addEventListener('staff-permissions-changed',clear);doc.addEventListener('medical-case-context-changed',clear);win.addEventListener('pagehide',clear);
  render.dispose=()=>{disposed=true;clear();disposeDownloads();modal.removeEventListener('cancel',escape);modal.remove();doc.removeEventListener('staff-permissions-changed',clear);doc.removeEventListener('medical-case-context-changed',clear);win.removeEventListener('pagehide',clear);};
  return render;
 }
 return {mount};
});
