(function(root,factory){const c=typeof module==='object'&&module.exports;const value=factory(c?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore);if(c)module.exports=value;else root.MedicalDashboardData=value;})(typeof window==='object'?window:globalThis,function(core){
 'use strict';
 // Atomic summary/reminder snapshot from the approved scoped dashboard producer.
 const states=['NEW','TO_CONTACT','APPOINTED','WAITING_FORM','FORM_COMPLETED','COMPLETED'],filters=['all','pending-contact','in-progress','completed'];
 const category=s=>['NEW','TO_CONTACT'].includes(s)?'pending-contact':s==='COMPLETED'?'completed':states.includes(s)?'in-progress':null;
 const count=x=>Number.isSafeInteger(x)&&x>=0;
 function adaptSummary(x){if(!x||typeof x.snapshotId!=='string'||!x.snapshotId||!core.utc(x.generatedAtUtc)||!x.byStatus||!count(x.total)||states.some(s=>!count(x.byStatus[s]))||Object.keys(x.byStatus).length!==6||states.reduce((sum,s)=>sum+x.byStatus[s],0)!==x.total)core.invalid();
  return {snapshotId:x.snapshotId,generatedAtUtc:x.generatedAtUtc,total:x.total,pendingContact:x.byStatus.NEW+x.byStatus.TO_CONTACT,inProgress:x.byStatus.APPOINTED+x.byStatus.WAITING_FORM+x.byStatus.FORM_COMPLETED,completed:x.byStatus.COMPLETED};}
 function adaptReminders(x,summary,filter){if(!x||x.snapshotId!==summary.snapshotId||x.generatedAtUtc!==summary.generatedAtUtc||x.filter!==filter||!count(x.totalCount)||!Array.isArray(x.items)||x.items.length>20||x.items.length>x.totalCount||!(x.nextCursor===null||typeof x.nextCursor==='string'&&x.nextCursor.length>0&&x.nextCursor.length<=2000)||new Set(x.items.map(i=>i?.reminderId)).size!==x.items.length)core.invalid();
  if(Object.hasOwn(x,'page')&&(!Number.isInteger(x.page)||x.page<1||x.pageSize!==20||x.totalPages!==Math.ceil(x.totalCount/x.pageSize)||typeof x.snapshotToken!=='string'||!x.snapshotToken||x.snapshotToken.length>2000))core.invalid();
  return {...x,items:x.items.map((r,index)=>{if(!r||!core.uuid(r.caseId)||typeof r.reminderId!=='string'||!r.reminderId||r.reminderId.length>200||!states.includes(r.caseStatus)||r.casePriority!=='NORMAL'||!core.utc(r.updatedAtUtc)||!['APPOINTMENT','FOLLOW_UP','QUESTIONNAIRE'].includes(r.kind)||['title','caseCode','displayName'].some(k=>typeof r[k]!=='string'||!r[k].trim()||r[k].length>500)||!(r.assessmentDate===null||core.date(r.assessmentDate))||!(r.dueDate==null||core.date(r.dueDate))||filter!=='all'&&category(r.caseStatus)!==filter)core.invalid();return {...r,originalIndex:index};})};}
 function sort(items,filter='all'){return [...items].sort((a,b)=>(filter==='completed'?0:Number(b.casePriority==='HIGH')-Number(a.casePriority==='HIGH'))||b.updatedAtUtc.localeCompare(a.updatedAtUtc)||a.reminderId.localeCompare(b.reminderId));}
 function createSnapshotReader({cookieFetch}={}){return async({filter,cursor,pageSize,page,snapshotToken})=>{
  if(typeof cookieFetch!=='function'||!filters.includes(filter)||pageSize!==20||!(cursor===null||typeof cursor==='string'&&cursor.length>0&&cursor.length<=2000))throw new core.OperationError(400);
  const query=new URLSearchParams({filter,pageSize:String(pageSize)});if(page!==undefined){if(!Number.isInteger(page)||page<1||page>100000)throw new core.OperationError(400);query.set('page',String(page));if(snapshotToken)query.set('snapshot',snapshotToken);}else if(cursor!==null)query.set('cursor',cursor);
  let response;try{response=await cookieFetch('/api/medical/dashboard?'+query,{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});}catch{throw new core.OperationError(0);}
  let value;try{value=await response.json();}catch{throw new core.OperationError(response.ok?0:response.status);}
  if(!response.ok){const error=new core.OperationError(response.status);error.code=value?.code==='CURSOR_EXPIRED'?'CURSOR_EXPIRED':null;throw error;}
  if(response.status!==200||!response.headers.get('content-type')?.includes('application/json'))throw new core.OperationError(0);
  return value;
 };}
 function createClient({enabled=false,summaryReader,reminderReader,snapshotReader}={}){return {async read(filter='all',cursor=null,paging={}){if(!enabled)throw new core.OperationError(403);if(!filters.includes(filter)||!(cursor===null||typeof cursor==='string'))throw new core.OperationError(400);
  let summary,reminders;
  if(typeof snapshotReader==='function'){const value=await snapshotReader({filter,cursor,pageSize:20,...paging});summary=adaptSummary(value?.summary);reminders=adaptReminders(value?.reminders,summary,filter);}
  else{if(typeof summaryReader!=='function'||typeof reminderReader!=='function')throw new core.OperationError(400);summary=adaptSummary(await summaryReader());reminders=adaptReminders(await reminderReader({filter,cursor,pageSize:20,snapshotId:summary.snapshotId}),summary,filter);}
  return {summary,reminders:{...reminders,items:sort(reminders.items,filter)}};}};}
 function attach(doc,{client,getContext,enabled=false}={}){if(!enabled)return {dispose(){}};
  const panel=doc.querySelector('.todo-panel'),list=doc.getElementById('todo-list'),empty=panel.querySelector('.todo-empty'),result=panel.querySelector('.todo-result-count'),buttons=[...panel.querySelectorAll('[data-filter-case-status]')],stats=[...doc.querySelectorAll('.dashboard-stat-value')];
  let epoch=0,filter='all',nextCursor=null,snapshot=null,disposed=false,busy=false,page=1,totalPages=0,snapshotToken=null,cursors=[null];
  const controls=doc.createElement('div');controls.className='todo-pagination';panel.querySelector('.todo-filters').after(controls);
  const hint=panel.querySelector('.todo-filter-hint');hint.textContent='依最近更新時間排列。';
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const reload=node('button','重新查詢','text-button'),next=node('button','下一頁','text-button');reload.type=next.type='button';const previous=node('button','上一頁','text-button'),pageLabel=node('span','');previous.type='button';controls.append(reload,previous,pageLabel,next);
  const key=()=>{const c=getContext();return c&&typeof c.sessionKey==='string'&&c.sessionKey&&c.canReadDashboard===true?c.sessionKey:'';};
  function clear(){epoch++;busy=false;page=1;totalPages=0;snapshotToken=null;cursors=[null];previous.disabled=true;pageLabel.textContent="";nextCursor=null;snapshot=null;stats.forEach(n=>n.textContent='未提供');list.replaceChildren();empty.hidden=false;empty.textContent='提醒資料尚未提供';result.textContent='未提供';next.disabled=true;reload.disabled=!key();buttons.forEach(b=>b.disabled=!key());}
  async function load(cursor=null,recovering=false,replace=false,targetPage=1,keepSnapshot=false){if(disposed||busy&&!replace)return;if(!key()){clear();return;}const e=++epoch,k=key(),selectedFilter=filter;busy=true;if(cursor===null&&targetPage===1&&!keepSnapshot){page=1;snapshotToken=null;cursors=[null];nextCursor=null;snapshot=null;}previous.disabled=true;next.disabled=reload.disabled=true;buttons.forEach(b=>b.disabled=!key());stats.forEach(n=>n.textContent='未提供');list.replaceChildren();empty.hidden=false;empty.textContent='正在載入…';result.textContent='未提供';
   try{const data=await client.read(selectedFilter,cursor,cursor!==null&&!snapshotToken?{}:{page:targetPage,...(snapshotToken?{snapshotToken}:{})});if(disposed||e!==epoch||k!==key())return;if((targetPage!==1||keepSnapshot)&&snapshot&&(data.summary.snapshotId!==snapshot.snapshotId||data.summary.generatedAtUtc!==snapshot.generatedAtUtc))core.invalid();if(data.reminders.nextCursor!==null&&(data.reminders.nextCursor===cursor||!data.reminders.items.length))core.invalid();snapshot=data.summary;nextCursor=data.reminders.nextCursor;page=targetPage;totalPages=data.reminders.totalPages??0;snapshotToken=data.reminders.snapshotToken??null;cursors[page]=nextCursor;pageLabel.textContent="第 "+page+" 頁"+(totalPages?"／共 "+totalPages+" 頁":"");['total','pendingContact','inProgress','completed'].forEach((name,i)=>stats[i].textContent=String(data.summary[name]));
    for(const r of data.reminders.items){
     const li=node('li',undefined,'todo-item'),person=node('div',undefined,'case-person'),identity=node('span',undefined,'case-identity');
     // Current producers supply a masked displayName; retain the legacy identifier-only fallback.
     const suppliedName=r.displayName.trim(),hasName=suppliedName!==r.caseCode.trim()&&!/^CASE(?:[-_\s]|$)/i.test(suppliedName)&&!core.uuid(suppliedName);
     const name=suppliedName;
     const avatar=node('span',undefined,'case-avatar');avatar.setAttribute('aria-hidden','true');
     if(hasName&&/^[\p{Script=Han}]/u.test(name))avatar.textContent=Array.from(name)[0];
     else{const svg=doc.createElementNS('http://www.w3.org/2000/svg','svg'),use=doc.createElementNS('http://www.w3.org/2000/svg','use');use.setAttribute('href','#icon-person');svg.append(use);avatar.append(svg);}
     identity.append(node('strong',hasName?name:'姓名未提供'),node('small',r.caseCode,'todo-case-code'));person.append(avatar,identity);
     const details=node('div',undefined,'todo-details'),dates=node('div',undefined,'todo-tracking-dates');
     const updated=node('time',new Intl.DateTimeFormat('en-CA',{timeZone:'Asia/Taipei',year:'numeric',month:'2-digit',day:'2-digit'}).format(new Date(r.updatedAtUtc)).replaceAll('-','/'),'todo-updated-at');updated.setAttribute('datetime',r.updatedAtUtc);
     const update=node('p','最近更新：','todo-meta todo-update');update.append(updated);dates.append(update);
     if(r.assessmentDate){const assessment=node('p','評估日期：','todo-meta todo-assessment'),date=node('time',r.assessmentDate.replaceAll('-','/'),'todo-assessment-date');date.setAttribute('datetime',r.assessmentDate);assessment.append(date);dates.append(assessment);}
     details.append(node('h3',r.title),dates);
     const actions=node('div',undefined,'todo-actions'),badges=node('div',undefined,'todo-badges has-reminder-badge');
     badges.append(node('span',({'pending-contact':'待聯繫','in-progress':'進行中',completed:'已完成'})[category(r.caseStatus)],'todo-case-status'));
     const priority=node('span','—','todo-normal-priority');priority.setAttribute('aria-label','優先程度：一般');badges.append(priority);
     // Use the supplied follow-up dueDate only; never derive questionnaire deadlines.
     const deadline=node('span',r.dueDate?r.dueDate.replaceAll('-','/'):'—','todo-deadline-unavailable');deadline.setAttribute('aria-label',r.dueDate?'預計完成日期：'+r.dueDate:'期限未提供');badges.append(deadline);
     const link=node('a','查看個案','text-button');link.href='case-detail.html?source=api&caseId='+r.caseId;link.setAttribute('aria-label','查看個案：'+(hasName?name+' ':'')+r.caseCode);
     actions.append(badges,link);li.append(person,details,actions);list.append(li);
    }
    result.textContent='本頁 '+data.reminders.items.length+' 筆，共 '+data.reminders.totalCount+' 筆提醒';empty.hidden=data.reminders.items.length>0;empty.textContent='目前沒有符合條件的提醒。';
   }catch(error){if(!disposed&&e===epoch&&k===key()){if((targetPage!==1||keepSnapshot)&&!recovering&&error.status===409&&error.code==='CURSOR_EXPIRED'){nextCursor=null;snapshot=null;return await load(null,true,true);}snapshotToken=null;totalPages=0;page=1;pageLabel.textContent='';cursors=[null];nextCursor=null;stats.forEach(n=>n.textContent='未提供');list.replaceChildren();empty.textContent=error instanceof core.OperationError?error.message:'無法載入資料，請重新查詢。';}}
   finally{if(e===epoch&&!disposed){busy=false;reload.disabled=!key();previous.disabled=page<=1;next.disabled=snapshotToken?page>=totalPages:!nextCursor;buttons.forEach(b=>{b.disabled=!key();b.classList.toggle('is-selected',b.dataset.filterCaseStatus===filter);b.setAttribute('aria-pressed',String(b.dataset.filterCaseStatus===filter));});}}
  }
  const handlers=buttons.map(b=>{const fn=()=>{if(busy&&filter===b.dataset.filterCaseStatus)return;filter=b.dataset.filterCaseStatus;void load(null,false,true);};b.addEventListener('click',fn);return ()=>b.removeEventListener('click',fn);});
  const refresh=()=>load(),advance=()=>{if(!busy&&(snapshotToken?page<totalPages:nextCursor))load(snapshotToken?null:nextCursor,false,false,page+1,true);},back=()=>{if(!busy&&page>1){if(!snapshotToken&&page===2)load();else load(snapshotToken?null:cursors[page-2],false,false,page-1,true);}};previous.addEventListener('click',back);reload.addEventListener('click',refresh);next.addEventListener('click',advance);
  const changed=()=>{if(key())load();else clear();};doc.addEventListener('medical-case-data-changed',changed);doc.defaultView.addEventListener('focus',changed);const off=core.lifecycle(doc,clear);clear();load();
  return {reload:refresh,dispose(){disposed=true;clear();off();handlers.forEach(f=>f());reload.removeEventListener('click',refresh);next.removeEventListener('click',advance);previous.removeEventListener('click',back);doc.removeEventListener('medical-case-data-changed',changed);doc.defaultView.removeEventListener('focus',changed);controls.remove();}};
 }
 return Object.freeze({createSnapshotReader,states,filters,category,sort,adaptSummary,adaptReminders,createClient,attach});
});
