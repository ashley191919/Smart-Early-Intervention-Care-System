(function(root,factory){const c=typeof module==='object'&&module.exports;const value=factory(c?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore,c?require('./medical-assessment-assignments.js'):root.MedicalAssessmentAssignments);if(c)module.exports=value;else root.MedicalAssessmentAssignmentsController=value;})(typeof window==='object'?window:globalThis,function(core,api){
 'use strict';
 function attach(doc,{client,getContext,enabled=false}={}){if(!enabled)return {dispose(){}};
  const $=id=>doc.getElementById(id),panel=$('detail-panel-assignments'),modal=$('assignment-modal'),confirm=$('assignment-confirm-modal'),feedback=$('assignment-feedback');
  let directoryEpoch=0,directoryKey='',historyEpoch=0,candidateLoading=false,disposed=false,candidateEpoch=0,page=1,candidates=[],selected=new Set(),directory=new Map(),intent=null;
  const context=()=>{const c=getContext();return c?.role==='CASE_MANAGER'?c:null;};
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const extra=node('div',undefined,'parent-binding-actions');panel.querySelector('.assignment-panel').append(extra);
  const button=(text,fn,parent=extra)=>{const b=node('button',text,'contact-secondary-button');b.type='button';b.addEventListener('click',fn);parent.append(b);return b;};
  const reload=button('重新載入分配',()=>{close();confirm.close();directoryKey='';return store.load();}),historyButton=button('查詢分配歷程',readHistory),history=node('ol');history.setAttribute('aria-label','評估分配歷程');extra.after(history);
  const paging=node('div',undefined,'parent-binding-actions');$('assignment-options-THERAPIST').parentElement.parentElement.after(paging);
  const previous=button('上一頁',()=>loadCandidates(page-1),paging),next=button('下一頁',()=>loadCandidates(page+1),paging),searchButton=button('搜尋',()=>loadCandidates(1),paging),candidateNote=node('p');paging.after(candidateNote);
  const confirmFeedback=node('p');confirmFeedback.setAttribute('role','status');$('assignment-confirm-summary').after(confirmFeedback);candidateNote.setAttribute('role','status');
  const guarded=()=>context()&&store.canWrite()&&['ready','empty'].includes(store.snapshot().phase)&&!['saving','conflict','uncertain','confirmed'].includes(store.snapshot().writePhase);
  const store=core.createStore({client,getContext:context,readPermission:api.readPermission,writePermission:api.writePermission,onChange:render,onSaved:detail=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-assignment-data-changed',{detail}))});
  async function mutate(action,id,input){
   const result=await store.mutate(action,id,input);
   if(result.writeStatus===409&&result.writePhase==='conflict'){
    close();confirm.close();directoryKey='';await store.load();feedback.hidden=false;feedback.textContent='資料已變更，已重新查詢；請確認後再操作。';
   }
   return result;
  }
  function render(s=store.snapshot()){if(disposed)return;const set=s.rows[0],ready=!!set&&s.phase==='ready',write=guarded()&&!candidateLoading;
   modal.querySelectorAll('input').forEach(input=>input.disabled=!write);
   $('assignment-content').hidden=!ready;$('assignment-access').hidden=ready;$('assignment-access').textContent=s.phase==='loading'?'正在載入…':s.message||'無法使用此項操作。';
   $('assignment-add').hidden=!ready;$('assignment-add').disabled=!write;$('assignment-save').disabled=!write;$('assignment-confirm-save').disabled=!write;
   reload.disabled=s.phase==='loading'||s.writePhase==='saving';historyButton.disabled=!ready||s.writePhase==='saving';
   feedback.hidden=!s.writeMessage;feedback.textContent=s.writeMessage||'';
   confirmFeedback.textContent=s.writeMessage||'';if(modal.open&&s.writeMessage)candidateNote.textContent=s.writeMessage;
   const list=$('assignment-list');list.replaceChildren();$('assignment-empty').hidden=!!set?.current.length;
   const people=set?.current||[];for(const [key,value]of [['total',people.length],['doctors',people.filter(p=>directory.get(p.evaluatorUserId)?.professionalType==='DOCTOR').length],['therapists',people.filter(p=>directory.get(p.evaluatorUserId)?.professionalType==='THERAPIST').length]])$('assignment-count-'+key).textContent=key!=='total'&&people.some(p=>!directory.has(p.evaluatorUserId))?'未提供':String(value);
   for(const person of people){const item=node('li',undefined,'assignment-person'),copy=node('div',undefined,'assignment-person-identity');copy.style.overflowWrap='anywhere';const metadata=directory.get(person.evaluatorUserId);copy.append(node('strong',metadata?.displayName||person.evaluatorUserId));if(metadata)copy.append(node('span',(metadata.professionalType==='DOCTOR'?'醫師':'治療師')+' · '+metadata.specialty));const remove=button('解除分配',()=>{if(!guarded())return;intent={kind:'revoke',id:person.assignmentId};$('assignment-confirm-summary').textContent=directory.get(person.evaluatorUserId)?.displayName||person.evaluatorUserId;confirm.showModal();$('assignment-confirm-cancel').focus();},item);remove.disabled=!write;item.prepend(copy);list.append(item);}
   if(ready)void hydrate(set);
   if(!ready){history.replaceChildren();if(modal.open)modal.close();if(confirm.open)confirm.close();}
  }
  async function hydrate(set){
   const k=JSON.stringify(context())+':'+set.revision;if(k===directoryKey)return;directoryKey=k;
   const token=++directoryEpoch,missing=new Set(set.history.map(p=>p.evaluatorUserId).filter(id=>!directory.has(id)));
   if(!missing.size)return;
   try{for(let page=1;page<=100000&&missing.size;page++){
     const c=context();if(!c)return;const rows=await client.candidates(c.caseId,'',page);
     if(disposed||token!==directoryEpoch||k!==JSON.stringify(context())+':'+store.snapshot().rows[0]?.revision)return;
     rows.forEach(p=>{directory.set(p.userId,p);missing.delete(p.userId);});if(rows.length<20)break;
   }render();}catch(error){if(!disposed&&token===directoryEpoch){feedback.hidden=false;feedback.textContent='無法載入人員詳細資料；請重新載入查詢。';}}
  }
  function options(){for(const type of ['DOCTOR','THERAPIST'])$('assignment-options-'+type).replaceChildren();
   for(const p of candidates){const group=$('assignment-options-'+p.professionalType);if(!group)continue;const label=node('label',undefined,'assignment-option'),check=node('input'),copy=node('span');check.type='checkbox';check.value=p.userId;check.checked=selected.has(p.userId);check.disabled=!guarded();copy.append(node('strong',p.displayName),node('small',p.specialty));check.addEventListener('change',()=>{if(!guarded())return;check.checked?selected.add(p.userId):selected.delete(p.userId);$('assignment-selected-count').textContent=selected.size;});label.append(check,copy);group.append(label);}
   $('assignment-selected-count').textContent=selected.size;
  }
  async function loadCandidates(target=1){if(!guarded()||target<1)return;candidateLoading=true;candidates=[];options();render();const token=++candidateEpoch,k=JSON.stringify(context());candidateNote.textContent='正在載入…';previous.disabled=next.disabled=searchButton.disabled=true;
   try{const rows=await client.candidates(context().caseId,$('assignment-search').value,target);if(disposed||token!==candidateEpoch||JSON.stringify(context())!==k)return;
    if(rows.some(p=>!['DOCTOR','THERAPIST'].includes(p.professionalType)))throw new core.OperationError(0);
    candidates=rows;page=target;rows.forEach(p=>directory.set(p.userId,p));options();render();candidateNote.textContent=rows.length?'第 '+page+' 頁':'沒有符合搜尋條件的人員';previous.disabled=page===1;next.disabled=rows.length<20;
   }catch(e){if(token===candidateEpoch){candidates=[];options();candidateNote.textContent=e instanceof core.OperationError?e.message:'無法載入候選人員。';previous.disabled=next.disabled=true;if([401,403,404].includes(e.status)){clear();$('assignment-access').textContent=e.message;}}}
   finally{if(token===candidateEpoch){candidateLoading=false;searchButton.disabled=false;render();}}
  }
  async function readHistory(){const c=context(),token=++historyEpoch;if(!c)return;try{const x=await client.history(c.caseId);if(disposed||token!==historyEpoch||JSON.stringify(c)!==JSON.stringify(context()))return;if(x.revision!==store.snapshot().rows[0]?.revision){await store.load();return;}history.replaceChildren(...x.history.map(h=>node('li',(directory.get(h.evaluatorUserId)?.displayName||h.evaluatorUserId)+'：'+new Date(h.assignedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'})+(h.revokedAtUtc?'，解除時間：'+new Date(h.revokedAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'}):'，有效'))));if(!x.history.length)history.append(node('li','目前沒有分配歷程。'));}catch(e){if(token===historyEpoch){history.replaceChildren(node('li',e.message||'無法讀取歷程。'));}}}
  const listeners=[];const bind=(id,event,fn)=>{const el=$(id);el.addEventListener(event,fn);listeners.push(()=>el.removeEventListener(event,fn));};
  const close=()=>{candidateEpoch++;candidateLoading=false;selected.clear();candidates=[];modal.close();$('assignment-add').focus();};
  bind('assignment-search','keydown',e=>{if(e.key==='Enter'){e.preventDefault();loadCandidates(1);}});
  bind('assignment-add','click',()=>{if(!guarded())return;selected=new Set(store.snapshot().rows[0].current.map(p=>p.evaluatorUserId));$('assignment-search').value='';modal.showModal();$('assignment-search').focus();loadCandidates(1);});
  bind('assignment-save','click',async()=>{if(!guarded())return;const set=store.snapshot().rows[0],added=[...selected].filter(id=>!set.current.some(p=>p.evaluatorUserId===id)),removed=set.current.some(p=>!selected.has(p.evaluatorUserId));if(removed){intent={kind:'replace',ids:[...selected]};$('assignment-confirm-summary').textContent='將解除：'+set.current.filter(p=>!selected.has(p.evaluatorUserId)).map(p=>directory.get(p.evaluatorUserId)?.displayName||p.evaluatorUserId).join('、');modal.close();confirm.showModal();$('assignment-confirm-cancel').focus();return;}
   await mutate(added.length===1?'add':'replace',set.caseId,added.length===1?added[0]:[...selected]);if(store.snapshot().lastConfirmed)close();});
  for(const id of ['assignment-close','assignment-cancel'])bind(id,'click',close);
  modal.addEventListener('cancel',close);listeners.push(()=>modal.removeEventListener('cancel',close));
  const closeConfirm=()=>{const previousIntent=intent;intent=null;confirm.close();if(previousIntent?.kind==='replace'&&guarded()){modal.showModal();$('assignment-search').focus();}else $('assignment-add').focus();};for(const id of ['assignment-confirm-close','assignment-confirm-cancel'])bind(id,'click',closeConfirm);
  const escapeConfirm=e=>{e.preventDefault();closeConfirm();};confirm.addEventListener('cancel',escapeConfirm);listeners.push(()=>confirm.removeEventListener('cancel',escapeConfirm));
  bind('assignment-confirm-save','click',async()=>{if(!intent||!guarded())return;const operation=intent;await mutate(operation.kind==='replace'?'replace':'revoke',store.snapshot().rows[0].caseId,operation.kind==='replace'?operation.ids:operation.id);if(store.snapshot().lastConfirmed){intent=null;confirm.close();close();}});
  const clear=()=>{directoryEpoch++;historyEpoch++;directoryKey='';candidateLoading=false;candidateEpoch++;directory.clear();candidates=[];selected.clear();intent=null;store.clear();history.replaceChildren();candidateNote.textContent='';options();render();};const off=core.lifecycle(doc,clear);store.load();
  return {store,dispose(){clear();disposed=true;off();listeners.forEach(f=>f());extra.remove();history.remove();paging.remove();candidateNote.remove();confirmFeedback.remove();}};
 }
 return Object.freeze({attach});
});
