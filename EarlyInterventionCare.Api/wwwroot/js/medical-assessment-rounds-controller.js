(function(root,factory){const c=typeof module==='object'&&module.exports,value=factory(c?require('./medical-assessment-rounds.js'):root.MedicalAssessmentRounds);if(c)module.exports=value;else root.MedicalAssessmentRoundsController=value;})(typeof window==='object'?window:globalThis,function(rounds){
 'use strict';
 function attach(form,{client,getContext}={}){
  const doc=form.ownerDocument,win=doc.defaultView,summary=doc.querySelector('.assign-case-summary'),status=doc.getElementById('assignment-status'),group=doc.getElementById('assign-forms-group'),confirm=doc.getElementById('assign-confirm');let disposed=false;
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const labels={NEW:'新建',TO_CONTACT:'待聯繫',APPOINTED:'已預約',WAITING_FORM:'待填表',FORM_COMPLETED:'表單已完成',COMPLETED:'已結案'};
  for(const selector of ['.assign-demo-note','.assign-list-head','.assign-selection-summary','#assign-invitation-demo'])doc.querySelector(selector)?.remove();
  doc.getElementById('assign-selection-hint').textContent='選擇已發布版本及填答對象，指派至目前評估輪次。';
  const chooser=node('select',undefined,'assign-date-control');chooser.setAttribute('aria-label','表單版本');group.querySelector('.assign-form-list').replaceChildren(chooser);
  const settings=form.querySelector('[aria-labelledby="assign-deadline-title"]');settings.removeAttribute('aria-labelledby');
  const roundValue=node('p'),required=node('input');required.type='checkbox';required.checked=true;const requiredLabel=node('label',' 必要問卷');requiredLabel.prepend(required);
  const manage=node('a','返回表單紀錄管理輪次','text-button');manage.href='case-detail.html?source=api&caseId='+encodeURIComponent(getContext()?.caseId||'')+'&tab=forms';
  settings.replaceChildren(node('h2','指派設定'),roundValue,requiredLabel,node('p','必要問卷納入當輪完成度，與問卷內必填題目不同。'),manage);
  const retry=node('button','重試查詢','contact-secondary-button');retry.type='button';retry.hidden=true;status.after(retry);
  const flow=rounds.createFlow({client,getContext,onChange:render,includeHistory:false});
  function render(state=flow.snapshot()){
   if(disposed)return;const data=state.data,current=data?.completion.currentRound,write=state.phase==='ready'&&flow.canManage()&&rounds.canAssign(current);
   status.hidden=!state.message;status.textContent=state.message||'';retry.hidden=state.phase!=='error';form.hidden=summary.hidden=!data;
   chooser.disabled=required.disabled=!write;confirm.disabled=!write||!chooser.value;
   roundValue.textContent=current?'目前第 '+current.assignmentRound+' 輪 · '+(current.assignmentsConfirmedAtUtc?'已確認指派':'尚未確認指派')+' · 必要問卷 '+current.requiredSubmittedCount+' / '+current.requiredTaskCount:'未提供目前輪次。';
   if(!data)return;manage.href='case-detail.html?source=api&caseId='+encodeURIComponent(data.detail.caseId)+'&tab=forms';const dd=summary.querySelectorAll('dd');[data.detail.childName,data.detail.caseCode,labels[data.detail.caseStatus]].forEach((v,i)=>dd[i].textContent=v);
   const selected=chooser.value;chooser.replaceChildren(node('option','請選擇問卷'));chooser.options[0].value='';for(const v of data.versions){const o=node('option',[v.questionnaireTitle,v.respondentRole==='PARENT'?'家長':'教師','版本 '+v.versionNumber].join(' · '));o.value=v.questionnaireVersionId;chooser.append(o);}chooser.value=selected;confirm.disabled=!write||!chooser.value;
  }
  const submit=async e=>{e.preventDefault();const state=flow.snapshot(),version=state.data?.versions.find(v=>v.questionnaireVersionId===chooser.value);if(confirm.disabled||!version)return;const result=await flow.mutate('assign',{version,required:required.checked});if(result.lastConfirmed){status.hidden=false;status.textContent=result.phase==='ready'?'已指派表單。':'已指派表單，但重新查詢失敗，請重試查核。';}};
  const selected=()=>render(),reload=()=>flow.load();chooser.addEventListener('change',selected);form.addEventListener('submit',submit);retry.addEventListener('click',reload);
  const clear=()=>{flow.clear();render();status.hidden=false;status.textContent='請重新確認登入狀態與權限後載入資料。';};
  const authenticated=()=>{clear();void flow.load();};doc.addEventListener('staff-authenticated',authenticated);doc.addEventListener('staff-permissions-changed',clear);win.addEventListener('pagehide',clear);doc.addEventListener('medical-case-context-changed',clear);
  if(getContext())void flow.load();else render();
  return {flow,dispose(){clear();disposed=true;doc.removeEventListener('staff-authenticated',authenticated);doc.removeEventListener('staff-permissions-changed',clear);win.removeEventListener('pagehide',clear);doc.removeEventListener('medical-case-context-changed',clear);chooser.removeEventListener('change',selected);form.removeEventListener('submit',submit);retry.remove();}};
 }
 return Object.freeze({attach});
});
