(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-contact-records-api.js"):root.MedicalContactRecordsCandidate);if(common)module.exports=value;else root.MedicalContactRecordsController=value;})(typeof window==="object"?window:globalThis,function(candidate){
 "use strict";
 function attach(doc,{client,getContext,enabled=false,events=doc,pageSize=20}={}){
  if(!enabled)return {dispose(){}};
  const eventTargets=[...new Set([events,doc.defaultView])];
  const flow=candidate.createFlow({client,getContext,pageSize}),list=doc.querySelector('#detail-contact-timeline'),form=doc.querySelector('#contact-form'),modal=doc.querySelector('#contact-modal'),open=doc.querySelector('#add-contact-record'),feedback=doc.querySelector('#contact-success'),submit=form.querySelector('[type=submit]');
  const summary=doc.querySelector('#detail-contact-summary');
  let summaryEpoch=0;
  const setSummary=text=>{if(summary){summary.removeAttribute('data-contact-status');summary.querySelector('dd').textContent=text;}};
  async function loadSummary(){
   const c=getContext(),epoch=++summaryEpoch,key=JSON.stringify(c);
   if(!c?.permissions?.includes('case.contact_record.read')){setSummary('無查閱權限');return;}
   setSummary('載入中…');
   try{const rows=await client.list(c.caseId,1,1);if(!disposed&&epoch===summaryEpoch&&key===JSON.stringify(getContext()))setSummary(rows.length?({CONTACTED:'已聯絡',NO_ANSWER:'未接',NEEDS_FOLLOW_UP:'需再次聯絡'}[rows[0].contactResult]):'待聯絡');}
   catch(error){if(!disposed&&epoch===summaryEpoch&&key===JSON.stringify(getContext()))setSummary(error.status===403?'無查閱權限':error.status===401?'請重新登入':'查詢失敗，請重試');}
  }
  const ui=doc.defaultView.MedicalTrackingUi,pager=ui.pager(list.parentElement,{label:'聯絡紀錄',size:pageSize,load:page=>load(page)});let disposed=false;
  let empty=doc.getElementById('detail-contact-empty');
  if(!empty){empty=ui.node(doc,'div',undefined,'detail-empty');empty.id='detail-contact-empty';empty.append(ui.node(doc,'h3','目前尚無聯絡紀錄'),ui.node(doc,'p','此個案尚待聯絡主要聯絡人。'));list.after(empty);}
  const sourceClient=doc.defaultView.MedicalFollowUpTasks?.createClient({enabled:true,cookieFetch:(...args)=>doc.defaultView.StaffAuth.cookieFetch(...args)});let sourceEpoch=0;const sourceCache=new Map();
  const ids=['contactDate' ,'contactTime','contactMethod','contactTarget','contactResult','contactNote'];
  const methods={PHONE:'電話',SMS:'簡訊',OTHER:'其他'},targets={PRIMARY_CONTACT:'主要聯絡人',OTHER_FAMILY:'其他家屬'},results={CONTACTED:'已聯絡',NO_ANSWER:'未接',NEEDS_FOLLOW_UP:'需再次聯絡'};
  function render(){if(disposed)return;const state=flow.snapshot(),busy=state.writePhase==='saving';
   if([401,403,404].includes(state.status)||[401,403,404].includes(state.writeStatus)){form.reset();modal.close();}
   const renderEpoch=++sourceEpoch;list.replaceChildren();list.setAttribute('aria-label','聯絡紀錄');list.setAttribute('aria-busy',String(state.phase==='loading'));
   for(const r of state.rows){
    const item=ui.node(doc,'li',undefined,'detail-contact-item'),article=ui.node(doc,'article'),heading=ui.node(doc,'h3'),time=ui.node(doc,'time',ui.date(r.contactDate)+' '+r.contactTime);
    item.dataset.contactStatus=r.contactResult;time.setAttribute('datetime',r.contactDate+'T'+r.contactTime);heading.append(time);
    const badge=ui.node(doc,'span',results[r.contactResult],'detail-tracking-badge'+(r.contactResult==='CONTACTED'?'':' is-neutral'));
    article.append(heading,ui.fields(doc,[['聯絡方式',methods[r.contactMethod]],['聯絡結果',badge],['聯絡對象',targets[r.contactTarget]]],'detail-contact-meta'),ui.node(doc,'p',r.note,'detail-contact-note'));
    if(sourceClient&&getContext()?.permissions?.includes('case.follow_up_task.read')){
     const source=ui.node(doc,'p','來源待辦：正在載入…','detail-contact-note');article.append(source);const c=getContext();
     const cacheKey=JSON.stringify(c)+r.contactRecordId;if(!sourceCache.has(cacheKey))sourceCache.set(cacheKey,sourceClient.bySource(c.caseId,r.contactRecordId));
     void sourceCache.get(cacheKey).then(x=>{if(!disposed&&renderEpoch===sourceEpoch&&JSON.stringify(c)===JSON.stringify(getContext()))source.textContent=x?'來源待辦：'+({PENDING:'待處理',COMPLETED:'已完成',CANCELLED:'已取消'}[x.status])+' · '+ui.date(x.dueDate):'此聯絡紀錄尚無來源待辦';}).catch(()=>{if(!disposed&&renderEpoch===sourceEpoch)source.textContent='無法取得來源待辦摘要';});
    }
    if(['NO_ANSWER','NEEDS_FOLLOW_UP'].includes(r.contactResult)&&getContext()?.permissions?.includes('case.follow_up_task.write')){
     const b=ui.node(doc,'button','建立聯絡待辦','contact-secondary-button');b.type='button';
     b.addEventListener('click',()=>doc.dispatchEvent(new doc.defaultView.CustomEvent('medical-follow-up-source',{detail:{contactRecordId:r.contactRecordId}})));article.append(b);
    }item.append(article);list.append(item);
   }
   empty.hidden=state.phase!=='empty'||state.page!==1;list.hidden=state.phase==='empty';pager.update(state);
   open.disabled=(Array.isArray(getContext()?.permissions)&&!getContext().permissions.includes('case.contact_record.create'))||!['CASE_MANAGER','MEDICAL_STAFF'].includes(getContext()?.role)||busy||state.writePhase==='uncertain'||['idle','loading','error'].includes(state.phase);
   submit.disabled=busy||state.writePhase==='saved'||(state.writePhase!=='uncertain'&&open.disabled);
   ids.forEach(id=>{const e=doc.getElementById(id);e.disabled=busy;const error=doc.getElementById(id+'-error'),message=state.errors?.[id];if(error){error.hidden=!message;error.textContent=message||'';}e.setAttribute('aria-invalid',String(!!message));});
   doc.getElementById('contactNote-count').textContent=doc.getElementById('contactNote').value.length+' / 500';
   const message=(state.writeMessage||'')+(state.writePhase==='uncertain'?'再次送出時會先確認並重新查詢，不會重送原操作。':'');feedback.hidden=!message;feedback.textContent=message;
   let notice=form.querySelector('[data-contact-api-feedback]');if(!notice){notice=doc.createElement('p');notice.dataset.contactApiFeedback='';notice.setAttribute('role','status');form.append(notice);}notice.textContent=message||(state.errors?'請確認欄位內容。':'');
  }
  async function load(page){void loadSummary();sourceCache.clear();const pending=flow.load(page);render();await pending;render();}
  function show(){if(open.disabled||!flow.newRecord())return;form.reset();render();modal.showModal();doc.getElementById('contactDate').focus();}
  const close=()=>{modal.close();open.focus();};
  async function save(e){e.preventDefault();if(submit.disabled)return;
   if(flow.snapshot().writePhase==='uncertain'){
    if(!doc.defaultView.confirm('將關閉填寫視窗並重新查詢聯絡紀錄，取代尚未儲存的輸入。請先確認紀錄是否已建立；本次不會重送。是否繼續？'))return;
    modal.close();form.reset();flow.clear();await load(1);return;
   }
   const input=Object.fromEntries(ids.map(id=>[id,doc.getElementById(id).value]));input.note=input.contactNote;
   const pending=flow.create(input);render();await pending;render();if(flow.snapshot().writePhase==='saved'){void loadSummary();modal.close();form.reset();open.focus();}}
  function clear(){summaryEpoch++;setSummary('未提供');sourceEpoch++;sourceCache.clear();flow.clear();form.reset();modal.close();render();}
  const onInput=e=>{flow.clearError(e.target.id);render();};
  form.addEventListener('submit',save);form.addEventListener('input',onInput);open.addEventListener('click',show);
  const closers=['contact-modal-close','contact-modal-cancel'].map(id=>doc.getElementById(id));closers.forEach(b=>b.addEventListener('click',close));
  eventTargets.forEach(target=>target.addEventListener('pagehide',clear));eventTargets.forEach(target=>target.addEventListener('staff-permissions-changed',clear));eventTargets.forEach(target=>target.addEventListener('medical-case-context-changed',clear));
  const changed=()=>{sourceCache.clear();render();};doc.addEventListener('medical-case-data-changed',changed);
  void load(1);return {reload:()=>load(1),dispose(){clear();disposed=true;doc.removeEventListener('medical-case-data-changed',changed);pager.dispose();form.removeEventListener('submit',save);form.removeEventListener('input',onInput);open.removeEventListener('click',show);closers.forEach(b=>b.removeEventListener('click',close));eventTargets.forEach(target=>target.removeEventListener('pagehide',clear));eventTargets.forEach(target=>target.removeEventListener('staff-permissions-changed',clear));eventTargets.forEach(target=>target.removeEventListener('medical-case-context-changed',clear));}};
 }
 return Object.freeze({attach});
});
