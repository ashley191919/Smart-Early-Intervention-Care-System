(function(root,factory){const c=typeof module==='object'&&module.exports,value=factory(c?require('./medical-assessment-rounds.js'):root.MedicalAssessmentRounds);if(c)module.exports=value;else root.MedicalAssessmentRoundsController=value;})(typeof window==='object'?window:globalThis,function(rounds){
 'use strict';
 function attach(form,{client,getContext}={}){
  const doc=form.ownerDocument,win=doc.defaultView,summary=doc.querySelector('.assign-case-summary'),status=doc.getElementById('assignment-status'),group=doc.getElementById('assign-forms-group'),confirm=doc.getElementById('assign-confirm');let disposed=false,intent=null;
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const labels={NEW:'新建',TO_CONTACT:'待聯繫',APPOINTED:'已預約',WAITING_FORM:'待填表',FORM_COMPLETED:'表單已完成',COMPLETED:'已結案'},states={PENDING:'待填',IN_PROGRESS:'填寫中',SUBMITTED:'已提交',CANCELLED:'已取消'};
  for(const selector of ['.assign-demo-note','.assign-list-head','.assign-selection-summary','#assign-invitation-demo'])doc.querySelector(selector)?.remove();
  doc.getElementById('assign-selection-hint').textContent='選擇已發布版本及填答角色；指派至後端當前評估輪次。';
  const chooser=node('select',undefined,'assign-date-control');chooser.setAttribute('aria-label','表單版本');group.querySelector('.assign-form-list').replaceChildren(chooser);
  const settings=form.querySelector('[aria-labelledby="assign-deadline-title"]');settings.removeAttribute('aria-labelledby');
  const roundValue=node('strong'),required=node('input');required.type='checkbox';required.checked=true;const requiredLabel=node('label',' 必填');requiredLabel.prepend(required);settings.replaceChildren(node('h2','指派設定'),roundValue,requiredLabel);
  const panel=node('section',undefined,'panel assign-section'),info=node('p'),progress=node('p'),actions=node('div',undefined,'parent-binding-actions'),currentList=node('ul'),historyList=node('ul'),aggregate=node('p'),history=node('ol');panel.append(node('h2','目前評估輪次'),info,progress,actions,node('h3','當輪問卷任務'),currentList,node('h3','歷史輪次問卷'),historyList,node('h3','跨輪次統計'),aggregate,node('h3','個案狀態異動歷程'),history);panel.style.overflowWrap='anywhere';form.before(panel);
  const button=(text,fn,parent=actions)=>{const n=node('button',text,'contact-secondary-button');n.type='button';n.addEventListener('click',fn);parent.append(n);return n;};
  const reload=button('重新載入問卷與任務',()=>flow.load()),actionButtons={};for(const [action,text]of [['next','開啟下一輪評估'],['confirm','確認指派完成'],['reopen','重新開啟指派']])actionButtons[action]=button(text,()=>open(action));
  const modal=node('dialog',undefined,'contact-modal');modal.id='assessment-round-modal';modal.setAttribute('aria-labelledby','assessment-round-modal-title');const card=node('div',undefined,'contact-modal-card'),heading=node('h2');heading.id='assessment-round-modal-title';const description=node('p'),reason=node('textarea');reason.id='assessment-cancel-reason';reason.maxLength=500;reason.rows=4;reason.setAttribute('aria-label','取消原因');const reasonLabel=node('label','取消原因（必填，最多 500 字）');reasonLabel.htmlFor=reason.id;const reasonField=node('div',undefined,'contact-field');reasonField.append(reasonLabel,reason);const error=node('p');error.setAttribute('role','status');const modalActions=node('div',undefined,'contact-modal-actions');const dismiss=button('返回',()=>modal.close(),modalActions),accept=button('確認',submitIntent,modalActions);card.style.overflowWrap='anywhere';card.append(heading,description,reasonField,error,modalActions);modal.append(card);doc.body.append(modal);
  const flow=rounds.createFlow({client,getContext,onChange:render});
  function render(state=flow.snapshot()){
   if(disposed)return;const data=state.data,ready=state.phase==='ready',current=data?.completion.currentRound,write=ready&&flow.canManage();
   status.hidden=!state.message;status.textContent=state.message||'';form.hidden=summary.hidden=!data;panel.hidden=false;panel.setAttribute('aria-busy',String(state.phase==='loading'||state.phase==='saving'));
   info.textContent=data?'目前輪次：'+(current?.assignmentRound??'未確認')+' · '+(current?.assignmentsConfirmedAtUtc?'已確認指派完成':'尚未確認指派完成'):'正在查詢當前輪次…';
   if(state.phase==='error')info.textContent=state.message;
   progress.textContent=current?`當輪必要問卷：已提交 ${current.requiredSubmittedCount} / ${current.requiredTaskCount}；${current.allRequiredSubmitted?'必要問卷已完成':'尚未符合完成條件'}。`:'未提供當輪完成度。';
   roundValue.textContent='指派至目前輪次：'+(current?.assignmentRound??'未確認');
   chooser.disabled=required.disabled=!write||!rounds.canAssign(current);confirm.disabled=chooser.disabled||!chooser.value;reload.disabled=['saving','loading'].includes(state.phase);accept.disabled=!ready;
   for(const [action,b]of Object.entries(actionButtons))b.disabled=!write||!rounds.canChange(current,action);
   currentList.replaceChildren();historyList.replaceChildren();history.replaceChildren();
   if(!data){aggregate.textContent='未提供';return;}
   const dd=summary.querySelectorAll('dd');[data.detail.childName,data.detail.caseCode,labels[data.detail.caseStatus]].forEach((v,i)=>dd[i].textContent=v);
   const selected=chooser.value;chooser.replaceChildren(node('option','請選擇問卷'));chooser.options[0].value='';for(const v of data.versions){const o=node('option',[v.questionnaireTitle,v.respondentRole==='PARENT'?'家長':'教師',v.versionNumber].join(' · '));o.value=v.questionnaireVersionId;chooser.append(o);}chooser.value=selected;confirm.disabled=chooser.disabled||!chooser.value;
   for(const task of data.tasks){const li=node('li'),text=[task.questionnaireTitle,task.respondentRole==='PARENT'?'家長':'教師','第 '+task.assignmentRound+' 輪',task.isRequired?'必要':'非必要',states[task.taskStatus]].join(' · ');li.append(node('p',text));
    if(task.taskStatus==='CANCELLED')li.append(node('p','取消者：'+(task.cancelledByUserId??'未提供')+'；取消時間：'+(task.cancelledAtUtc?new Date(task.cancelledAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'}):'未提供')+'；原因：'+(task.cancellationReason??'未提供')));
    if(task.taskStatus==='SUBMITTED'&&getContext()?.permissions?.includes('questionnaire.result.read')){const link=node('a','查看歷史填答結果','text-button');link.href='response-detail.html?source=api&caseId='+data.detail.caseId+'&taskId='+task.taskId;li.append(link);}
    if(write&&rounds.canCancel(current,task))button('取消指派',()=>open('cancel',task),li);
    (task.assignmentRound===current?.assignmentRound?currentList:historyList).append(li);
   }
   if(!currentList.children.length)currentList.append(node('li','當輪尚無問卷任務。'));if(!historyList.children.length)historyList.append(node('li','目前沒有歷史輪次問卷。'));
   const c=data.completion;aggregate.textContent=`全部輪次：${c.totalTaskCount} 份任務；必要已提交 ${c.requiredSubmittedCount} / ${c.requiredTaskCount}。不作為當輪完成判定。`;
   for(const h of data.history?.items??[])history.append(node('li',new Date(h.changedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'})+' · '+labels[h.oldStatus]+' → '+labels[h.newStatus]));
   if(!getContext()?.permissions?.includes('case.status_history.read'))history.append(node('li','您沒有查閱狀態歷程的權限。'));
  }
  function open(action,task){const state=flow.snapshot(),current=state.data?.completion.currentRound;if(state.phase!=='ready'||!flow.canManage()||(action==='cancel'?!rounds.canCancel(current,task):!rounds.canChange(current,action)))return;
   intent={action,task};heading.textContent=action==='cancel'?'確認取消問卷指派':actionButtons[action].textContent;reason.value='';reasonField.hidden=action!=='cancel';error.textContent='';
   description.textContent=action==='confirm'?'請確認本輪問卷指派範圍。確認後須先重新開啟指派，才能追加或取消問卷。\n'+state.data.tasks.filter(t=>t.assignmentRound===current.assignmentRound&&t.taskStatus!=='CANCELLED').map(t=>t.questionnaireTitle+'（'+t.respondentRole+'、'+(t.isRequired?'必要':'非必要')+'）').join('、'):action==='cancel'?task.questionnaireTitle+'：取消後保留原任務與歷史紀錄，已提交結果不會刪除。':action==='next'?'將開啟下一輪評估，歷史輪次與填答結果會保留。':'重新開啟後可調整當輪指派；調整後需再次確認指派完成。';modal.showModal();(action==='cancel'?reason:dismiss).focus();
  }
  async function submitIntent(){if(!intent||accept.disabled)return;const operation=intent;if(operation.action==='cancel'&&(!reason.value.trim()||reason.value.trim().length>500)){error.textContent='請填寫取消原因（最多 500 字）。';reason.focus();return;}
   const result=await flow.mutate(operation.action,{task:operation.task,reason:reason.value});modal.close();intent=null;if(result.lastConfirmed)doc.dispatchEvent(new win.CustomEvent('medical-case-data-changed',{detail:{caseId:getContext()?.caseId}}));
  }
  const submit=async e=>{e.preventDefault();const state=flow.snapshot(),version=state.data?.versions.find(v=>v.questionnaireVersionId===chooser.value);if(confirm.disabled||!version)return;await flow.mutate('assign',{version,required:required.checked});};
  const selected=()=>render();chooser.addEventListener('change',selected);form.addEventListener('submit',submit);
  const clear=()=>{flow.clear();modal.close();intent=null;render();status.hidden=false;status.textContent='請重新確認登入狀態與權限後載入資料。';info.textContent='當前輪次資料已清除。';};
  const authenticated=()=>{clear();void flow.load();};doc.addEventListener('staff-authenticated',authenticated);doc.addEventListener('staff-permissions-changed',clear);win.addEventListener('pagehide',clear);doc.addEventListener('medical-case-context-changed',clear);
  if(getContext())void flow.load();else render();
  return {flow,dispose(){clear();disposed=true;doc.removeEventListener('staff-authenticated',authenticated);doc.removeEventListener('staff-permissions-changed',clear);win.removeEventListener('pagehide',clear);doc.removeEventListener('medical-case-context-changed',clear);chooser.removeEventListener('change',selected);form.removeEventListener('submit',submit);panel.remove();modal.remove();}};
 }
 return Object.freeze({attach});
});
