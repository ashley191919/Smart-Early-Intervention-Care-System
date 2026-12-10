(function(root,factory){const c=typeof module==='object'&&module.exports,value=factory(c?require('./medical-assessment-rounds.js'):root.MedicalAssessmentRounds);if(c)module.exports=value;else root.MedicalAssessmentRoundsController=value;})(typeof window==='object'?window:globalThis,function(rounds){
 'use strict';
 function attach(form,{client,getContext}={}){
  const doc=form.ownerDocument,win=doc.defaultView,summary=doc.querySelector('.assign-case-summary'),status=doc.getElementById('assignment-status'),group=doc.getElementById('assign-forms-group'),confirm=doc.getElementById('assign-confirm'),list=group.querySelector('.assign-form-list');
  let disposed=false;const selections=new Map();
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const roleName=role=>role==='PARENT'?'家長':'幼兒園教師';
  for(const selector of ['.assign-demo-note','#assign-invitation-demo'])doc.querySelector(selector)?.remove();
  doc.getElementById('assign-selection-hint').textContent='同一份問卷可同時勾選家長與幼兒園教師，兩者為不同填答項目。必要問卷各自設定，納入當輪完成度。';
  const roundValue=node('p',undefined,'assign-round-info');group.querySelector('legend').after(roundValue);
  const deadline=doc.getElementById('assignmentDeadline');deadline.disabled=true;deadline.required=false;deadline.value='';
  doc.querySelector('#assign-deadline-title label').textContent='填寫期限';
  doc.getElementById('assign-deadline-hint').textContent='填寫期限目前無法設定，待正式功能接線後開放；此日期不影響教師授權。';
  const retry=node('button','重試查詢','assign-secondary-button');retry.type='button';retry.hidden=true;status.after(retry);
  const feedback=doc.getElementById('assign-feedback');
  const flow=rounds.createFlow({client,getContext,onChange:render,includeHistory:false});
  const eligible=(v,data)=>win.MedicalApi.uuid(v.questionnaireId)&&v.versionStatus==='PUBLISHED'&&!data.tasks.some(t=>t.assignmentRound===data.completion.currentRound?.assignmentRound&&t.questionnaireId===v.questionnaireId&&t.respondentRole===v.respondentRole);
  function counts(){
   const values=[...selections.values()];doc.getElementById('assign-selected-count').textContent='已選擇 '+values.length+' 份問卷';
   for(const [id,role] of [['assign-parent-count','PARENT'],['assign-teacher-count','TEACHER']])doc.getElementById(id).textContent=roleName(role)+'：'+values.filter(v=>v.version.respondentRole===role).length+' 份';
   feedback.hidden=values.length<=1;feedback.textContent=values.length>1?'目前每次可確認指派 1 份問卷。多份指派尚待正式接線，請保留一份後再確認；本次尚未建立任何問卷任務。':'';
   confirm.disabled=flow.snapshot().phase!=='ready'||!flow.canManage()||!rounds.canAssign(flow.snapshot().data?.completion.currentRound)||!values.length;
  }
  function render(state=flow.snapshot()){
   if(disposed)return;const data=state.data,current=data?.completion.currentRound,write=state.phase==='ready'&&flow.canManage()&&rounds.canAssign(current);
   status.hidden=!state.message;status.textContent=state.message||'';retry.hidden=state.phase!=='error';form.hidden=summary.hidden=!data;
   if(!data){selections.clear();list.replaceChildren();summary.querySelectorAll('dd').forEach(n=>n.replaceChildren());counts();return;}
   for(const [id,item] of selections)if(!data.versions.some(v=>v.questionnaireVersionId===id&&eligible(v,data)))selections.delete(id);
   roundValue.textContent=current?'目前評估輪次：第 '+current.assignmentRound+' 輪 · '+(!flow.canManage()?'無指派權限':rounds.canAssign(current)?'可新增指派':'目前不可新增指派'):'未提供目前評估輪次，目前不可新增指派。';
   const dd=summary.querySelectorAll('dd'),chars=Array.from(data.detail.childName.trim()),person=node('span',undefined,'case-person');
   person.append(node('span',chars[0]||'—','case-avatar'),node('strong',chars.length<2?'○':chars[0]+'○'.repeat(Math.max(1,chars.length-2))+(chars.length>2?chars.at(-1):'')));dd[0].replaceChildren(person);dd[1].textContent=data.detail.caseCode;
   const category=win.MedicalCases.category(data.detail.caseStatus);dd[2].replaceChildren(node('span',{'pending-contact':'待聯繫','in-progress':'進行中',completed:'已完成'}[category],'status-badge status-'+category));
   list.replaceChildren();const forms=new Map();
   for(const v of data.versions){const key=v.questionnaireId||v.questionnaireVersionId;if(!forms.has(key))forms.set(key,[]);forms.get(key).push(v);}
   for(const versions of forms.values()){
    const row=node('article',undefined,'assign-form-row'),name=node('h3',versions[0].questionnaireTitle,'assign-form-name');row.append(name);
    for(const role of ['PARENT','TEACHER']){
     const cell=node('div',undefined,'assign-role-cell'),items=versions.filter(v=>v.respondentRole===role);
     if(!items.length){const label=node('label',undefined,'assign-role-option'),box=node('input');box.type='checkbox';box.disabled=true;box.setAttribute('aria-label',name.textContent+' '+roleName(role));label.append(box,node('span',roleName(role),'assign-role-label'));cell.append(label,node('small','未提供適用版本','assign-option-hint'));}
     for(const v of items){
      const id=v.questionnaireVersionId,item=selections.get(id),reason=!win.MedicalApi.uuid(v.questionnaireId)?'缺少問卷識別資料':!eligible(v,data)?'本輪已指派（含已取消任務）':!flow.canManage()?'無指派權限':!rounds.canAssign(current)?'本輪不可新增指派':'';
      const label=node('label',undefined,'assign-role-option'),box=node('input');box.type='checkbox';box.name='assignmentItems';box.value=id;box.checked=!!item;box.disabled=!write||!!reason;box.setAttribute('aria-label',name.textContent+' '+roleName(role)+' 版本 '+v.versionNumber);
      label.append(box,node('span',roleName(role),'assign-role-label'));cell.append(label,node('small','版本 '+v.versionNumber,'assign-option-hint'));
      const requiredLabel=node('label',undefined,'assign-necessary'),required=node('input');required.type='checkbox';required.checked=item?.required??true;required.disabled=!write||!item;required.setAttribute('aria-label',name.textContent+' '+roleName(role)+' 版本 '+v.versionNumber+' 必要問卷');requiredLabel.append(required,doc.createTextNode('必要問卷'));cell.append(requiredLabel);
      if(reason)cell.append(node('small',reason,'assign-option-hint'));
      box.addEventListener('change',()=>{if(box.disabled)return;if(box.checked){for(const [key,selected] of selections)if(selected.version.questionnaireId===v.questionnaireId&&selected.version.respondentRole===role)selections.delete(key);selections.set(id,{version:v,required:required.checked});}else selections.delete(id);render();Array.from(list.querySelectorAll('input[name="assignmentItems"]')).find(n=>n.value===id)?.focus({preventScroll:true});});
      required.addEventListener('change',()=>{if(selections.has(id)&&!required.disabled)selections.get(id).required=required.checked;});
     }
     row.append(cell);
    }
    if(versions.some(v=>selections.has(v.questionnaireVersionId)))row.classList.add('is-selected');list.append(row);
   }
   if(!forms.size)list.append(node('p','目前沒有可指派的正式問卷版本。','assign-helper'));counts();
  }
  const submit=async e=>{e.preventDefault();const state=flow.snapshot();if(state.phase!=='ready'||!flow.canManage()||!rounds.canAssign(state.data?.completion.currentRound))return;
   const selected=[...selections.values()].filter(item=>state.data.versions.some(v=>v.questionnaireVersionId===item.version.questionnaireVersionId&&eligible(v,state.data)));
   if(selected.length!==1){counts();return;}const item=selected[0];const result=await flow.mutate('assign',{version:item.version,required:item.required});
   if(result.lastConfirmed){selections.clear();render(result);status.hidden=false;status.textContent=result.phase==='ready'?'已指派表單。':'已指派表單，但重新查詢失敗，請重試查核。';}
  };
  const reload=()=>flow.load();form.addEventListener('submit',submit);retry.addEventListener('click',reload);
  const clear=()=>{selections.clear();flow.clear();render();status.hidden=false;status.textContent='請重新確認登入狀態與權限後載入資料。';};
  const authenticated=()=>{clear();void flow.load();};doc.addEventListener('staff-authenticated',authenticated);doc.addEventListener('staff-permissions-changed',clear);win.addEventListener('pagehide',clear);doc.addEventListener('medical-case-context-changed',clear);
  if(getContext())void flow.load();else render();
  return {flow,dispose(){clear();disposed=true;doc.removeEventListener('staff-authenticated',authenticated);doc.removeEventListener('staff-permissions-changed',clear);win.removeEventListener('pagehide',clear);doc.removeEventListener('medical-case-context-changed',clear);form.removeEventListener('submit',submit);retry.remove();}};
 }
 return Object.freeze({attach});
});
