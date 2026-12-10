(function(root,factory){const c=typeof module==='object'&&module.exports;const value=factory(c?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore,c?require('./medical-assessment-assignments.js'):root.MedicalAssessmentAssignments,c?require('./medical-assignment-view.js'):root.MedicalAssignmentView);if(c)module.exports=value;else root.MedicalAssessmentAssignmentsController=value;})(typeof window==='object'?window:globalThis,function(core,api,view){
 'use strict';
 function attach(doc,{client,getContext,enabled=false}={}){
  if(!enabled)return {dispose(){}};
  const $=id=>doc.getElementById(id),win=doc.defaultView,panel=$('detail-panel-assignments'),modal=$('assignment-modal'),confirm=$('assignment-confirm-modal'),feedback=$('assignment-feedback');
  let directoryEpoch=0,directoryKey='',directoryReady=false,candidateLoading=false,disposed=false,candidateEpoch=0,page=1,candidates=[],selected=new Set(),directory=new Map(),intent=null,notice='',metadataError='',pendingAction=null,searchTimer;
  // The current formal service restricts both read and manage to CASE_MANAGER.
  const context=()=>{const c=getContext();return c?.role==='CASE_MANAGER'?c:null;};
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const button=(text,fn,parent,cls='contact-secondary-button')=>{const b=node('button',text,cls);b.type='button';b.addEventListener('click',fn);parent.append(b);return b;};
  const card=panel.querySelector('.assignment-panel'),retry=button('重試',retryRead,card);retry.hidden=true;retry.dataset.assignmentRetry='';
  const historyDetails=node('details',undefined,'assignment-history'),history=node('ol');history.setAttribute('aria-label','評估分配歷程');historyDetails.append(node('summary','分配歷程'),history);card.append(historyDetails);
  const paging=node('nav',undefined,'assignment-candidate-pagination');paging.setAttribute('aria-label','候選人分頁');$('assignment-options-THERAPIST').parentElement.parentElement.after(paging);
  const previous=button('‹',()=>loadCandidates(page-1),paging,'assignment-page-button'),currentPage=node('span','1','assignment-page-current'),next=button('›',()=>loadCandidates(page+1),paging,'assignment-page-button');previous.setAttribute('aria-label','上一頁候選人');next.setAttribute('aria-label','下一頁候選人');currentPage.setAttribute('aria-current','page');paging.insertBefore(currentPage,next);
  const unavailable=node('div',undefined,'assignment-unavailable');paging.before(unavailable);unavailable.hidden=true;
  const candidateNote=node('p');paging.after(candidateNote);candidateNote.setAttribute('role','status');
  const confirmFeedback=node('p');confirmFeedback.setAttribute('role','status');$('assignment-confirm-summary').after(confirmFeedback);
  const guarded=()=>context()&&store.canWrite()&&store.snapshot().phase==='ready'&&!['saving','conflict','uncertain','confirmed'].includes(store.snapshot().writePhase);
  const store=core.createStore({client,getContext:context,readPermission:api.readPermission,writePermission:api.writePermission,onChange:render,onSaved:detail=>{notice=view.success(pendingAction)+'正在重新查詢。';doc.dispatchEvent(new win.CustomEvent('medical-assignment-data-changed',{detail}));}});
  const person=id=>view.person(directory.get(id));
  const time=value=>new Date(value).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'});
  function render(s=store.snapshot()){
   if(disposed)return;const set=s.rows[0],ready=!!set&&s.phase==='ready',write=!!guarded()&&!candidateLoading,recoverable=store.canWrite()&&s.writePhase==='uncertain';
   modal.querySelectorAll('input').forEach(input=>input.disabled=!write||(unavailable.contains(input)&&!selected.has(input.value)));
   $('assignment-content').hidden=!ready;$('assignment-access').hidden=ready;$('assignment-access').textContent=s.phase==='loading'?'正在載入…':notice||s.message||'無法使用此項操作。';
   $('assignment-add').hidden=!ready;$('assignment-add').disabled=!write;$('assignment-save').disabled=!(write||recoverable);$('assignment-confirm-save').disabled=!(write||recoverable);
   retry.hidden=!(s.phase==='error'||metadataError||recoverable&&!modal.open&&!confirm.open);retry.disabled=s.phase==='loading'||s.writePhase==='saving';
   const message=(notice||s.writeMessage||'')+(metadataError?' '+metadataError:'')+(recoverable?'再次送出時會先確認並重新查詢，不會重送原操作。':'');
   feedback.hidden=!message;feedback.textContent=message;confirmFeedback.textContent=message;if(modal.open&&message)candidateNote.textContent=message;
   if(ready)void hydrate(set);
   const people=set?.current||[],list=$('assignment-list');list.replaceChildren();list.hidden=!people.length;$('assignment-empty').hidden=!!people.length;
   for(const [key,value]of Object.entries(view.stats(people,directory)))$('assignment-count-'+key).textContent=value===null?'未提供':String(value);
   for(const row of people){
    const metadata=person(row.evaluatorUserId),item=node('li',undefined,'assignment-person'),identity=node('div',undefined,'assignment-person-identity'),copy=node('div'),avatar=node('span',metadata.avatar,'case-avatar');avatar.setAttribute('aria-hidden','true');
    copy.append(node('strong',metadata.name),node('span',metadata.description,'assignment-specialty'));identity.append(avatar,copy);item.append(identity);
    const remove=button('解除分配',()=>{if(!guarded())return;intent={kind:'revoke',id:row.assignmentId};$('assignment-confirm-summary').textContent=metadata.name+' · '+metadata.description;confirm.showModal();$('assignment-confirm-cancel').focus();},item,'contact-secondary-button assignment-remove');remove.setAttribute('aria-label','解除分配：'+metadata.name);remove.disabled=!write;list.append(item);
   }
   historyDetails.hidden=!ready||!set.history.length;history.replaceChildren();
   if(ready)for(const row of set.history){const item=node('li');item.append(node('strong',person(row.evaluatorUserId).name),node('span','分配：'+time(row.assignedAtUtc)+(row.revokedAtUtc?'；解除：'+time(row.revokedAtUtc):'；目前有效')));history.append(item);}
   if(!ready){if(modal.open)modal.close();if(confirm.open)confirm.close();}
  }
  async function hydrate(set){
   const k=JSON.stringify(context())+':'+set.revision;if(k===directoryKey)return;directoryKey=k;directoryReady=false;metadataError='';directory.clear();
   const token=++directoryEpoch,missing=new Set(set.history.map(row=>row.evaluatorUserId)),loaded=new Map();if(!missing.size){directoryReady=true;return;}
   try{
    for(let number=1;number<=100000&&missing.size;number++){
     const c=context();if(!c)return;const rows=await client.candidates(c.caseId,'',number);
     if(disposed||token!==directoryEpoch||k!==JSON.stringify(context())+':'+store.snapshot().rows[0]?.revision)return;
     if(rows.some(row=>!['DOCTOR','THERAPIST'].includes(row.professionalType)))throw new core.OperationError(0);
     rows.forEach(row=>{loaded.set(row.userId,row);missing.delete(row.userId);});if(rows.length<20)break;
    }
    directory=loaded;directoryReady=true;if(modal.open)options();render();
   }catch(error){if(!disposed&&token===directoryEpoch){metadataError='無法載入人員詳細資料，請重試查核。';render();}}
  }
  function options(){
   for(const type of ['DOCTOR','THERAPIST'])$('assignment-options-'+type).replaceChildren();
   for(const row of candidates){
    const group=$('assignment-options-'+row.professionalType);if(!group)continue;const metadata=view.person(row),label=node('label',undefined,'assignment-option'),check=node('input'),copy=node('span');check.type='checkbox';check.value=row.userId;check.checked=selected.has(row.userId);check.disabled=!guarded();
    copy.append(node('strong',metadata.name),node('small',metadata.description));check.addEventListener('change',()=>{if(!guarded())return;check.checked?selected.add(row.userId):selected.delete(row.userId);$('assignment-selected-count').textContent=selected.size;});label.append(check,copy);group.append(label);
   }
   for(const type of ['DOCTOR','THERAPIST'])if(!$('assignment-options-'+type).children.length)$('assignment-options-'+type).append(node('p',candidateLoading?'正在載入…':'沒有符合搜尋條件的人員','assignment-search-empty'));
   unavailable.replaceChildren();const missing=directoryReady?(store.snapshot().rows[0]?.current||[]).filter(row=>!directory.has(row.evaluatorUserId)):[];unavailable.hidden=!missing.length;
   if(missing.length)unavailable.append(node('p','已分配人員（資料未提供）','assignment-search-empty'));
   for(const row of missing){
    const label=node('label',undefined,'assignment-option'),check=node('input'),copy=node('span');check.type='checkbox';check.value=row.evaluatorUserId;check.checked=selected.has(row.evaluatorUserId);check.disabled=!guarded()||!check.checked;
    copy.append(node('strong','未提供'),node('small','職稱未提供 · 專業類別未提供'));check.addEventListener('change',()=>{if(!guarded())return;if(check.checked){check.checked=selected.has(row.evaluatorUserId);return;}selected.delete(row.evaluatorUserId);options();render();});label.append(check,copy);unavailable.append(label);
   }
   $('assignment-selected-count').textContent=selected.size;
  }
  async function loadCandidates(target=1){
   if(!guarded()||target<1||target>100000)return;candidateLoading=true;candidates=[];options();render();const token=++candidateEpoch,k=JSON.stringify(context());candidateNote.textContent='正在載入…';previous.disabled=next.disabled=true;
   try{
    const rows=await client.candidates(context().caseId,$('assignment-search').value,target);if(disposed||token!==candidateEpoch||JSON.stringify(context())!==k)return;
    if(rows.some(row=>!['DOCTOR','THERAPIST'].includes(row.professionalType)))throw new core.OperationError(0);
    candidates=rows;page=target;rows.forEach(row=>directory.set(row.userId,row));options();render();candidateNote.textContent=rows.length?'':'沒有符合搜尋條件的人員';currentPage.textContent=String(page);paging.hidden=page===1&&rows.length<20;previous.disabled=page===1;next.disabled=rows.length<20||page>=100000;
   }catch(error){if(!disposed&&token===candidateEpoch){candidates=[];options();candidateNote.textContent=(error instanceof core.OperationError?error.message:'無法載入候選人員。')+'請重新搜尋或按 Enter 重試。';previous.disabled=next.disabled=true;if([401,403,404].includes(error.status))clear();}}
   finally{if(token===candidateEpoch){candidateLoading=false;options();render();}}
  }
  function close(){win.clearTimeout(searchTimer);candidateEpoch++;candidateLoading=false;selected.clear();candidates=[];modal.close();$('assignment-add').focus();render();}
  async function retryRead(){
   notice='';metadataError='';directoryKey='';directoryEpoch++;
   if(store.snapshot().phase==='ready'&&store.snapshot().writePhase!=='uncertain')return hydrate(store.snapshot().rows[0]);
   close();confirm.close();store.clear();await store.load();
  }
  async function recoverUnknown(){
   if(store.snapshot().writePhase!=='uncertain')return false;
   if(win.confirm('將關閉分配視窗並重新查詢最新資料，取代尚未儲存的選擇。本次不會重送，請先確認原操作是否已完成。是否繼續？'))await retryRead();return true;
  }
  async function mutate(action,id,input){
   notice='';pendingAction=action;const result=await store.mutate(action,id,input);pendingAction=null;if(disposed)return result;
   if(result.writeStatus===409&&result.writePhase==='conflict'){
    const review=modal.open||intent?.kind==='replace';intent=null;confirm.close();directoryKey='';notice='資料已變更，已重新查詢；尚未套用您的選擇，請確認後再操作。';await store.load();if(review&&guarded())modal.showModal();if(modal.open&&guarded())await loadCandidates(1);else{options();render();}
   }else if(result.lastConfirmed){notice=view.success(action)+(result.phase==='error'?'但重新查詢失敗，請重試查核。':'');render();}
   return result;
  }
  const listeners=[];const bind=(id,event,fn)=>{const el=$(id);el.addEventListener(event,fn);listeners.push(()=>el.removeEventListener(event,fn));};
  $('assignment-search').maxLength=100;
  bind('assignment-search','input',()=>{win.clearTimeout(searchTimer);searchTimer=win.setTimeout(()=>loadCandidates(1),250);});
  bind('assignment-search','keydown',event=>{if(event.key==='Enter'){event.preventDefault();win.clearTimeout(searchTimer);loadCandidates(1);}});
  bind('assignment-add','click',()=>{if(!guarded())return;notice='';selected=new Set(store.snapshot().rows[0].current.map(row=>row.evaluatorUserId));$('assignment-search').value='';modal.showModal();$('assignment-search').focus();loadCandidates(1);});
  bind('assignment-save','click',async()=>{
   if(await recoverUnknown()||!guarded())return;const set=store.snapshot().rows[0],added=[...selected].filter(id=>!set.current.some(row=>row.evaluatorUserId===id)),removed=set.current.filter(row=>!selected.has(row.evaluatorUserId));
   if(!added.length&&!removed.length){notice='評估人員分配未變更。';close();return;}
   if(removed.length){intent={kind:'replace',ids:[...selected]};$('assignment-confirm-summary').textContent='將解除：'+removed.map(row=>person(row.evaluatorUserId).name).join('、');modal.close();confirm.showModal();$('assignment-confirm-cancel').focus();return;}
   await mutate(added.length===1?'add':'replace',set.caseId,added.length===1?added[0]:[...selected]);if(store.snapshot().lastConfirmed)close();
  });
  for(const id of ['assignment-close','assignment-cancel'])bind(id,'click',close);
  const escape=event=>{event.preventDefault();close();};modal.addEventListener('cancel',escape);listeners.push(()=>modal.removeEventListener('cancel',escape));
  const closeConfirm=()=>{const previousIntent=intent;intent=null;confirm.close();if(previousIntent?.kind==='replace'&&guarded()){modal.showModal();$('assignment-search').focus();}else $('assignment-add').focus();render();};
  for(const id of ['assignment-confirm-close','assignment-confirm-cancel'])bind(id,'click',closeConfirm);
  const escapeConfirm=event=>{event.preventDefault();closeConfirm();};confirm.addEventListener('cancel',escapeConfirm);listeners.push(()=>confirm.removeEventListener('cancel',escapeConfirm));
  bind('assignment-confirm-save','click',async()=>{if(await recoverUnknown()||!intent||!guarded())return;const operation=intent;await mutate(operation.kind==='replace'?'replace':'revoke',store.snapshot().rows[0].caseId,operation.kind==='replace'?operation.ids:operation.id);if(store.snapshot().lastConfirmed){intent=null;confirm.close();close();}});
  function clear(){win.clearTimeout(searchTimer);directoryEpoch++;directoryKey='';directoryReady=false;candidateLoading=false;candidateEpoch++;directory.clear();candidates=[];selected.clear();intent=null;notice='';metadataError='';store.clear();$('assignment-search').value='';$('assignment-confirm-summary').textContent='';confirmFeedback.textContent='';candidateNote.textContent='';options();render();}
  const off=core.lifecycle(doc,clear);void store.load();
  return {store,dispose(){clear();disposed=true;off();listeners.forEach(unbind=>unbind());retry.remove();historyDetails.remove();unavailable.remove();paging.remove();candidateNote.remove();confirmFeedback.remove();}};
 }
 return Object.freeze({attach});
});
