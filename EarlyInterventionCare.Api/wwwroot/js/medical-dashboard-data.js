(function(root,factory){const c=typeof module==='object'&&module.exports;const value=factory(c?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore);if(c)module.exports=value;else root.MedicalDashboardData=value;})(typeof window==='object'?window:globalThis,function(core){
 'use strict';
 // Atomic summary/reminder snapshot from the approved scoped dashboard producer.
 const states=['NEW','TO_CONTACT','APPOINTED','WAITING_FORM','FORM_COMPLETED','COMPLETED'],filters=['all','pending-contact','in-progress','completed'];
 const category=s=>['NEW','TO_CONTACT'].includes(s)?'pending-contact':s==='COMPLETED'?'completed':states.includes(s)?'in-progress':null;
 const count=x=>Number.isSafeInteger(x)&&x>=0;
 function adaptSummary(x){if(!x||typeof x.snapshotId!=='string'||!x.snapshotId||!core.utc(x.generatedAtUtc)||!x.byStatus||!count(x.total)||states.some(s=>!count(x.byStatus[s]))||Object.keys(x.byStatus).length!==6||states.reduce((sum,s)=>sum+x.byStatus[s],0)!==x.total)core.invalid();
  return {snapshotId:x.snapshotId,generatedAtUtc:x.generatedAtUtc,total:x.total,pendingContact:x.byStatus.NEW+x.byStatus.TO_CONTACT,inProgress:x.byStatus.APPOINTED+x.byStatus.WAITING_FORM+x.byStatus.FORM_COMPLETED,completed:x.byStatus.COMPLETED};}
 function adaptReminders(x,summary,filter){if(!x||x.snapshotId!==summary.snapshotId||x.generatedAtUtc!==summary.generatedAtUtc||x.filter!==filter||!count(x.totalCount)||!Array.isArray(x.items)||x.items.length>10||x.items.length>x.totalCount||!(x.nextCursor===null||typeof x.nextCursor==='string'&&x.nextCursor.length>0&&x.nextCursor.length<=2000)||new Set(x.items.map(i=>i?.reminderId)).size!==x.items.length)core.invalid();
  if(!Number.isInteger(x.page)||x.page<1||x.page>100000||x.pageSize!==10||x.totalPages!==Math.ceil(x.totalCount/10)||typeof x.snapshotToken!=='string'||!x.snapshotToken||x.snapshotToken.length>2000||x.items.length!==Math.min(10,Math.max(0,x.totalCount-(x.page-1)*10)))core.invalid();
  return {...x,items:x.items.map((r,index)=>{if(!r||!core.uuid(r.caseId)||typeof r.reminderId!=='string'||!r.reminderId||r.reminderId.length>200||!states.includes(r.caseStatus)||r.casePriority!=='NORMAL'||!core.utc(r.updatedAtUtc)||!['APPOINTMENT','FOLLOW_UP','QUESTIONNAIRE'].includes(r.kind)||['title','caseCode','displayName'].some(k=>typeof r[k]!=='string'||!r[k].trim()||r[k].length>500)||!(r.assessmentDate===null||core.date(r.assessmentDate))||!(r.dueDate==null||core.date(r.dueDate))||filter!=='all'&&category(r.caseStatus)!==filter)core.invalid();return {...r,originalIndex:index};})};}
 function sort(items,filter='all'){return [...items].sort((a,b)=>(filter==='completed'?0:Number(b.casePriority==='HIGH')-Number(a.casePriority==='HIGH'))||b.updatedAtUtc.localeCompare(a.updatedAtUtc)||a.reminderId.localeCompare(b.reminderId));}
 function createSnapshotReader({cookieFetch}={}){return async({filter,page=1,pageSize=10,snapshotToken=null})=>{
  if(typeof cookieFetch!=='function'||!filters.includes(filter)||pageSize!==10||!Number.isInteger(page)||page<1||page>100000||!(snapshotToken===null||typeof snapshotToken==='string'&&snapshotToken.length>0&&snapshotToken.length<=2000))throw new core.OperationError(400);
  const query=new URLSearchParams({filter,page:String(page),pageSize:String(pageSize)});if(snapshotToken!==null)query.set('snapshot',snapshotToken);
  let response;try{response=await cookieFetch('/api/medical/dashboard?'+query,{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});}catch{throw new core.OperationError(0);}
  let value;try{value=await response.json();}catch{throw new core.OperationError(response.ok?0:response.status);}
  if(!response.ok){const error=new core.OperationError(response.status);error.code=value?.code==='CURSOR_EXPIRED'?'CURSOR_EXPIRED':null;throw error;}
  if(response.status!==200||!response.headers.get('content-type')?.includes('application/json'))throw new core.OperationError(0);
  return value;
 };}
 function createClient({enabled=false,summaryReader,reminderReader,snapshotReader}={}){return {async read(filter='all',page=1,snapshotToken=null){if(!enabled)throw new core.OperationError(403);if(!filters.includes(filter)||!Number.isInteger(page)||page<1||page>100000)throw new core.OperationError(400);
  let summary,reminders;
  if(typeof snapshotReader==='function'){const value=await snapshotReader({filter,page,pageSize:10,snapshotToken});summary=adaptSummary(value?.summary);reminders=adaptReminders(value?.reminders,summary,filter);}
  else{if(typeof summaryReader!=='function'||typeof reminderReader!=='function')throw new core.OperationError(400);summary=adaptSummary(await summaryReader());reminders=adaptReminders(await reminderReader({filter,page,pageSize:10,snapshotToken,snapshotId:summary.snapshotId}),summary,filter);}
  if(reminders.page!==page)core.invalid();
  return {summary,reminders:{...reminders,items:sort(reminders.items,filter)}};}};}
 function attach(doc,{client,getContext,enabled=false}={}){if(!enabled)return {dispose(){}};
  const panel=doc.querySelector('.todo-panel'),list=doc.getElementById('todo-list'),empty=panel.querySelector('.todo-empty'),result=panel.querySelector('.todo-result-count'),buttons=[...panel.querySelectorAll('[data-filter-case-status]')],stats=[...doc.querySelectorAll('.dashboard-stat-value')];
  let epoch=0,filter='all',snapshot=null,disposed=false,busy=false,page=1,totalPages=0,snapshotToken=null,ready=false;
  const controls=doc.createElement('div');controls.className='cases-list-footer';controls.hidden=true;
  const resultHome=result.parentElement,resultNext=result.nextSibling;
  result.classList.add('cases-range');const navigation=doc.createElement('nav');navigation.className='cases-pagination';navigation.setAttribute('aria-label','總覽提醒分頁');controls.append(result,navigation);panel.append(controls);
  const hint=panel.querySelector('.todo-filter-hint');hint.textContent='依最近更新時間排列。';
  const node=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
  const key=()=>{const c=getContext();return c&&typeof c.sessionKey==='string'&&c.sessionKey&&c.canReadDashboard===true?c.sessionKey:'';};
  function pagination(){
   navigation.replaceChildren();controls.hidden=!ready;
   const last=Math.max(1,totalPages),button=(label,target,disabled,current=false)=>{const b=node('button',label,'cases-page-button');b.type='button';b.disabled=disabled||busy||!key();b.setAttribute('aria-label',label==='‹'?'上一頁':label==='›'?'下一頁':'第 '+target+' 頁');b.setAttribute('aria-controls','todo-list');if(current){b.classList.add('is-current');b.setAttribute('aria-current','page');}b.addEventListener('click',()=>load(target));return b;};
   navigation.append(button('‹',page-1,page<=1));
   const pages=[...new Set([1,...Array.from({length:5},(_,i)=>page+i-2).filter(p=>p>=1&&p<=last),last])].sort((a,b)=>a-b);
   pages.forEach((number,i)=>{if(i&&number-pages[i-1]>1)navigation.append(node('span','…'));navigation.append(button(String(number),number,number===page,number===page));});
   navigation.append(button('›',page+1,page>=last));
  }
  function clear(){epoch++;busy=false;page=1;totalPages=0;snapshotToken=null;snapshot=null;ready=false;stats.forEach(n=>n.textContent='未提供');list.replaceChildren();empty.hidden=false;empty.textContent='提醒資料尚未提供';result.textContent='';pagination();buttons.forEach(b=>b.disabled=!key());}
  async function load(targetPage=1,{reset=false,recovering=false,replace=false}={}){
   if(disposed||busy&&!replace)return;if(!key()){clear();return;}
   const e=++epoch,k=key(),selectedFilter=filter;busy=true;
   if(reset){targetPage=1;snapshotToken=null;snapshot=null;page=1;totalPages=0;ready=false;}
   pagination();panel.setAttribute('aria-busy','true');list.replaceChildren();empty.hidden=false;empty.textContent='正在載入…';buttons.forEach(b=>b.disabled=!key());
   try{const data=await client.read(selectedFilter,targetPage,snapshotToken);if(disposed||e!==epoch||k!==key())return;
    if(snapshot&&(data.summary.snapshotId!==snapshot.snapshotId||data.summary.generatedAtUtc!==snapshot.generatedAtUtc))core.invalid();
    snapshot=data.summary;page=data.reminders.page;totalPages=data.reminders.totalPages;snapshotToken=data.reminders.snapshotToken;
    ['total','pendingContact','inProgress','completed'].forEach((name,i)=>stats[i].textContent=String(data.summary[name]));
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
     const priority=node('span','—','todo-normal-priority');priority.dataset.casePriorityUi='';priority.hidden=true;priority.setAttribute('aria-label','優先程度：一般');badges.append(priority);
     // Use the supplied follow-up dueDate only; never derive questionnaire deadlines.
     const deadline=node('span',r.dueDate?r.dueDate.replaceAll('-','/'):'—','todo-deadline-unavailable');deadline.setAttribute('aria-label',r.dueDate?'預計完成日期：'+r.dueDate:'期限未提供');badges.append(deadline);
     const link=node('a','查看個案','text-button');link.href='case-detail.html?source=api&caseId='+r.caseId;link.setAttribute('aria-label','查看個案：'+(hasName?name+' ':'')+r.caseCode);
     actions.append(badges,link);li.append(person,details,actions);list.append(li);
    }
    ready=true;result.textContent='共 '+data.reminders.totalCount+' 筆';empty.hidden=data.reminders.items.length>0;empty.textContent='目前沒有符合條件的提醒。';
   }catch(error){if(!disposed&&e===epoch&&k===key()){
    if(snapshotToken&&!recovering&&error.status===409&&error.code==='CURSOR_EXPIRED')return await load(1,{reset:true,recovering:true,replace:true});
    snapshotToken=null;snapshot=null;totalPages=0;page=1;ready=false;result.textContent='';stats.forEach(n=>n.textContent='未提供');list.replaceChildren();empty.hidden=false;empty.textContent=error instanceof core.OperationError?error.message:'無法載入資料，請重新查詢。';
   }}finally{if(e===epoch&&!disposed){busy=false;panel.setAttribute('aria-busy','false');pagination();buttons.forEach(b=>{b.disabled=!key();b.classList.toggle('is-selected',b.dataset.filterCaseStatus===filter);b.setAttribute('aria-pressed',String(b.dataset.filterCaseStatus===filter));});}}
  }
  const handlers=buttons.map(b=>{const fn=()=>{if(busy&&filter===b.dataset.filterCaseStatus)return;filter=b.dataset.filterCaseStatus;void load(1,{reset:true,replace:true});};b.addEventListener('click',fn);return ()=>b.removeEventListener('click',fn);});
  const refresh=()=>load(1,{reset:true}),changed=()=>{if(key())refresh();else clear();};doc.addEventListener('medical-case-data-changed',changed);doc.defaultView.addEventListener('focus',changed);const off=core.lifecycle(doc,clear);clear();refresh();
  return {reload:refresh,dispose(){disposed=true;clear();off();handlers.forEach(f=>f());doc.removeEventListener('medical-case-data-changed',changed);doc.defaultView.removeEventListener('focus',changed);result.classList.remove('cases-range');resultHome.insertBefore(result,resultNext?.parentElement===resultHome?resultNext:null);controls.remove();}};
 }
 return Object.freeze({createSnapshotReader,states,filters,category,sort,adaptSummary,adaptReminders,createClient,attach});
});
