/* Only an assigned task can save. Public blank templates provide content checks only. */
(async()=>{
 'use strict';const $=id=>document.getElementById(id),params=new URLSearchParams(location.search),fields=window.EarlyCareFormFields;
 const role=params.get('role')==='teacher'?'teacher':'parent',taskId=params.get('taskId'),template=params.get('template');
 const uuid=x=>typeof x==='string'&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(x);
 const isTemplate=!!template&&!taskId;
 const teacherApiBase=params.get('mode')==='parent-authorized'?'/api/teacher-workspace':'/api/dev/teacher-workspace';
 const back=isTemplate?'/questionnaire-library.html':role==='teacher'?('/teacher-workspace.html'+(params.get('mode')==='parent-authorized'?'?mode=parent-authorized':'')):'/parent-mvp-workspace.html';
 $('back').href=back;$('complete-back').href=back;
 const teacher=role==='teacher';
 document.body.dataset.workspaceRole=role;
 document.body.classList.add('parent-workspace', 'parent-shell');
 for (const sheet of document.querySelectorAll('[data-parent-theme]')) sheet.media = 'all';
 const sharedClasses = {
  '.questionnaire-frame':'app', '.questionnaire-sidebar':'sidebar', '.workspace-brand':'brand',
  '.questionnaire-navigation':'sidebar-menu', '.side-label':'nav-label', '.workspace-nav':'nav',
  '.shell':'workspace', '.shell > header':'topbar', '.workspace-identity':'parent-identity-menu',
  '#signout':'workspace-logout'
 };
 for (const [selector, name] of Object.entries(sharedClasses)) document.querySelector(selector).classList.add(name);
 const hospital = document.querySelector('.hospital-brand');
 hospital.querySelector('strong').classList.add('hospital-name');
 hospital.querySelector('[lang]').classList.add('hospital-english');
 $('workspace-label').textContent=$('identity-workspace').textContent=teacher?'教師填答工作台':'家長照顧工作台';
 $('identity-role').textContent=teacher?'幼兒園教師':'家長／照顧者';
 $('sidebar-caption').textContent=teacher?'教師填答工作台':'陪伴孩子的每一步';
 const labels=teacher?{home:'任務首頁',tasks:'本次問卷',help:'使用協助'}:{home:'我的首頁',tasks:'我的問卷',children:'我的孩子',help:'使用協助'};
 document.querySelectorAll('[data-workspace-page]').forEach(link=>{
  const page=link.dataset.workspacePage;
  if(!labels[page]||isTemplate){link.hidden=true;return;}
  link.querySelector('span').textContent=labels[page];
  const url=new URL(back,location.origin);if(page!=='home')url.searchParams.set('page',page);
  link.href=url.pathname+url.search;
 });

 if(isTemplate){$('back').hidden=false;$('back').textContent='返回空白表單';$('signout').closest('details').hidden=true;}
 const form=$('answer-form');let replayReceipt=null,definition,revision=null,busy=false,pending=null,baseline='',conflict=false,submitted=false,api,client;
 function error(e){$('error').textContent=e.message||'目前無法完成操作，請稍後重試。';$('error').hidden=false;}
 function lock(){form.querySelectorAll('input,select,textarea,button').forEach(e=>e.disabled=busy||submitted);
  if(!busy&&!submitted){fields.sync($('fields'),definition.questions);$('save').disabled=!!pending||conflict;$('submit').disabled=conflict;
   if(pending)form.querySelectorAll('input,select,textarea').forEach(e=>e.disabled=true);}
  $('submit').textContent=isTemplate?'檢查內容':pending?'重試原提交':'檢查並送出';}
 function input(){return {questionnaireVersionId:definition.questionnaireVersionId,respondentName:form.elements.respondentName.value.trim(),filledOn:form.elements.filledOn.value,
  respondentRelationship:role==='parent'?form.elements.relationship.value||null:undefined,answers:fields.read($('fields'),definition.questions),observation:null};}
 async function teacherApi(path,options={}){
  const response=await fetch(path,{credentials:'same-origin',cache:'no-store',...options});let value;
  try{const raw=await response.text();value=JSON.parse(raw.replace(/("revision"\s*:\s*)(\d+)(?=\s*[,}])/g,'$1"$2"'));}catch{throw new Error('無法確認伺服器回應。');}
  if(!response.ok)throw Object.assign(new Error('無法完成此操作，請確認登入資格或重新載入草稿。'),{status:response.status,code:value.code});return value;
 }
 function render(draft){
  if(draft.questionnaireVersionId!==definition.questionnaireVersionId||!Array.isArray(draft.answers))throw new Error('草稿版本不符。');
  if(new Set(draft.answers.map(x=>x.questionId)).size!==draft.answers.length||draft.answers.some(a=>!fields.validAnswer(definition.questions.find(q=>q.questionId===a.questionId)||{},a.optionValue)))throw new Error('草稿答案不符合表單版本。');
  form.elements.respondentName.value=draft.respondentName||'';form.elements.filledOn.value=draft.filledOn||'';form.elements.relationship.value=draft.respondentRelationship||'';
  $('fields').innerHTML=fields.render(definition.questions,draft.answers);fields.sync($('fields'),definition.questions);
  baseline=JSON.stringify(input());$('status').textContent=draft.updatedAtUtc?'上次保存：'+new Date(draft.updatedAtUtc).toLocaleString('zh-TW'):'尚未儲存草稿';
  form.hidden=false;lock();
 }
 async function load(){
  if(role==='parent'){render(await client.draft(taskId));return;}
  const d=await teacherApi(`${teacherApiBase}/tasks/${taskId}/draft`);
  if(d.taskId!==taskId||d.questionnaireVersionId!==definition.questionnaireVersionId||!/^\d+$/.test(String(d.revision)))throw new Error('無法確認草稿版本。');
  revision=String(d.revision);render(d);
 }
 function showReceipt(r){if(!uuid(r.responseId)||r.taskId!==taskId||r.questionnaireVersionId!==definition.questionnaireVersionId||!Number.isFinite(Date.parse(r.submittedAtUtc)))throw new Error('無法確認提交回執。');
  submitted=true;pending=null;
  const receiptQuery=new URLSearchParams({role,taskId,submitted:'true'});
  if(teacher&&params.get('mode')==='parent-authorized')receiptQuery.set('mode','parent-authorized');
  history.replaceState(null,'','/structured-questionnaire.html?'+receiptQuery);form.hidden=true;$('completed').hidden=false;$('status').textContent='伺服器已確認提交成功。';
  $('receipt-details').textContent='回執編號：'+r.responseId+'；提交時間：'+new Date(r.submittedAtUtc).toLocaleString('zh-TW')+'。提交後不能修改原始答案。';}
 try{
  if(isTemplate){const catalog=await(await fetch('/forms/catalog.json',{cache:'no-store'})).json(),item=catalog.find(x=>x.code===template);if(!item)throw new Error('找不到表單。');
   definition=await(await fetch('/forms/'+item.file,{cache:'no-store'})).json();definition.questions.forEach(q=>q.requiredOnSubmit=q.required);
   definition.questionnaireVersionId='';$('save').hidden=true;$('reload').hidden=true;$('signout').hidden=true;
  }else{
   if(!uuid(taskId)||location.protocol!=='https:')throw new Error('請從 HTTPS 任務清單開啟已授權的表單。');
   if(role==='parent'){api=window.EarlyCareParentClient.createClient(window.EarlyCareParentSession,fetch.bind(window));client=window.EarlyCareParentQuestionnaireClient.create(api,()=>crypto.randomUUID());
    definition=await window.EarlyCareParentClient.loadDefinition(api,taskId);
   }else if(params.get('submitted')==='true'){replayReceipt=await teacherApi(`${teacherApiBase}/tasks/${taskId}/receipt`);definition={schemaVersion:'forms-v2',title:'已提交的表單',questions:[],questionnaireVersionId:replayReceipt.questionnaireVersionId};
   }else{const workspace=await teacherApi(teacherApiBase+'/task'),assigned=workspace.questionnaires?.find(x=>x.taskId===taskId);
    if(!assigned?.definition||assigned.definition.respondentRole!=='TEACHER')throw new Error('無法取得本次授權的表單。');
    definition={...assigned.definition,questionnaireVersionId:assigned.versionId};definition.questions.forEach(q=>q.requiredOnSubmit=q.required);}
  }
  if(definition.schemaVersion!=='forms-v2'||!definition.questions.every(fields.valid))throw new Error('表單定義無法確認。');
  $('title').textContent=definition.title;$('instructions').textContent=definition.instructions||'';
  $('relationship-label').hidden=role==='teacher';form.elements.relationship.required=role==='parent';
  if(replayReceipt)showReceipt(replayReceipt);else if(isTemplate)render({questionnaireVersionId:'',respondentName:'',filledOn:'',answers:[]});else if(params.get('submitted')==='true'&&role==='parent')showReceipt(await client.receipt(taskId,definition.questionnaireVersionId));else await load();
 }catch(e){error(e);$('status').textContent='無法載入表單。';return;}
 form.addEventListener('input',()=>{fields.sync($('fields'),definition.questions);$('error').hidden=true;});
 form.addEventListener('change',()=>fields.sync($('fields'),definition.questions));
 function remindBeforeLeaving(){
  if(submitted||form.hidden)return false;
  const changed=JSON.stringify(input())!==baseline;
  if(!changed&&!busy&&!pending)return false;
  const dialog=$('unsaved-questionnaire');
  const canSave=changed&&!busy&&!pending&&!$('save').disabled;
  $('unsaved-message').textContent=busy
   ?'問卷正在處理，請稍候再離開。'
   :pending?'目前還無法確認送出結果，請先返回問卷確認。'
   :canSave?'這份問卷有尚未儲存的變更。請完成並送出，或先儲存草稿，下次再繼續。'
   :'這份問卷有尚未儲存的變更。請返回問卷查看提示並確認草稿狀態。';
  $('unsaved-save').hidden=!canSave;
  if(!dialog.open)dialog.showModal();
  return true;
 }
 if(!isTemplate){
  document.querySelector('.workspace-nav').addEventListener('click',event=>{
   if(!event.target.closest('[data-workspace-page]')||event.ctrlKey||event.metaKey||event.shiftKey||event.altKey)return;
   if(remindBeforeLeaving()){
    event.preventDefault();
    event.stopPropagation();
   }
  },true);
  $('unsaved-continue').addEventListener('click',()=>$('unsaved-questionnaire').close());
  $('unsaved-save').addEventListener('click',()=>{
   $('unsaved-questionnaire').close();
   $('save').click();
  });
 }
 $('save').addEventListener('click',async()=>{
  if(busy||conflict||pending)return;busy=true;lock();$('error').hidden=true;
  try{const p=input();let saved;
   if(role==='parent')saved=await client.save(taskId,p);
   else saved=await teacherApi(`${teacherApiBase}/tasks/${taskId}/draft`,{method:'PUT',headers:{'Content-Type':'application/json','X-Teacher-Draft':'1'},body:JSON.stringify({...p,expectedRevision:revision}).replace(/"expectedRevision":"(\d+)"/,'"expectedRevision":$1')});
   if(saved.taskId!==taskId||saved.questionnaireVersionId!==definition.questionnaireVersionId)throw new Error('草稿回應與任務不符。');
   if(role==='teacher'){if(BigInt(saved.revision)!==BigInt(revision)+1n)throw new Error('草稿版本不符。');revision=String(saved.revision);}
   render(saved);
  }catch(e){conflict=true;error(e);$('status').textContent='無法確認保存結果，輸入仍保留，請重新載入草稿後再繼續。';}
  finally{busy=false;lock();}
 });
 $('reload').addEventListener('click',async()=>{if(busy||pending)return;if(JSON.stringify(input())!==baseline&&!confirm('重新載入會以伺服器草稿取代尚未保存的輸入，確定繼續？'))return;
  busy=true;lock();try{await load();conflict=false;$('error').hidden=true;}catch(e){error(e);}finally{busy=false;lock();}});
 form.addEventListener('submit',async event=>{event.preventDefault();if(busy||conflict)return;fields.sync($('fields'),definition.questions);if(!form.reportValidity())return;
  if(isTemplate){$('status').textContent='內容檢查完成。';return;}
  if(!pending&&!confirm('確認送出這份表單？提交成功後不能修改原始答案。'))return;
  const p=input();if(pending&&JSON.stringify(p)!==pending.fingerprint){error(new Error('請保留原提交內容重試。'));return;}
  pending??={key:crypto.randomUUID(),fingerprint:JSON.stringify(p),body:JSON.stringify(p)};busy=true;lock();$('error').hidden=true;
  try{let receipt;
   if(role==='parent')receipt=await client.submit(taskId,p);
   else receipt=await teacherApi(`${teacherApiBase}/tasks/${taskId}/submit`,{method:'POST',headers:{'Content-Type':'application/json','X-Teacher-Submission':'1','Idempotency-Key':pending.key},body:pending.body});
   showReceipt(receipt);
  }catch(e){error(e);if(e.status&&e.status<500){pending=null;if(e.status===409)conflict=true;}
   else{$('status').textContent='尚未確認提交結果，請保留原內容重試。';$('receipt').hidden=false;}}
  finally{busy=false;lock();}
 });
 $('receipt').addEventListener('click',async()=>{if(busy)return;busy=true;lock();try{showReceipt(role==='parent'?await client.receipt(taskId,definition.questionnaireVersionId):await teacherApi(`${teacherApiBase}/tasks/${taskId}/receipt`));}catch(e){error(e);}finally{busy=false;lock();}});
 window.addEventListener('beforeunload',event=>{if(!submitted&&(pending||JSON.stringify(input())!==baseline)){event.preventDefault();event.returnValue='';}});
 $('signout').addEventListener('click',async()=>{if(!isTemplate&&remindBeforeLeaving())return;if(busy||pending)return;
  if(role==='parent'){window.EarlyCareParentSession.signOut();baseline=JSON.stringify(input());location.assign('/?role=parent');}
  else{try{const r=await fetch(teacherApiBase+'/logout',{method:'POST',credentials:'same-origin',cache:'no-store'});if(!r.ok)throw new Error('無法完成登出。');baseline=JSON.stringify(input());location.assign('/?role=teacher');}catch(e){error(e);}}
 });
})();
