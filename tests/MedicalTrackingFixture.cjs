'use strict';
// Synthetic, isolated contract fixture. No API proxy, secrets, database, real identity or durable storage.
const base=require('./MedicalBasicTabFixture.cjs');
function create(options={}){
 const f=base.create(options),id=f.record.caseId,actor='30000000-0000-4000-8000-000000000001',utc='2026-12-10T01:00:00Z',today='2026-12-10';
 let sequence=0;const guid=()=> '60000000-0000-4000-8000-'+String(++sequence).padStart(12,'0'),audit={createdByUserId:actor,updatedByUserId:actor,createdAtUtc:utc,updatedAtUtc:utc};
 const permissions=['case.contact_record.read','case.appointment.read','case.follow_up_task.read','case.status_history.read'];
 if(options.write!==false)permissions.push('case.contact_record.create','case.appointment.write','case.follow_up_task.write');
 f.permissions.push(...permissions.filter(p=>!(options.read===false&&p.endsWith('.read'))));
 const contacts=[],appointments=[],todos=[],calls=[],failures={},readFailures={};
 const snap=r=>Object.fromEntries(['appointmentId','caseId','assessmentDate','assessmentTime','assessmentType','note','status','revision'].map(k=>[k,r[k]]));
 function history(row,before,type){row.history.push({changeId:guid(),appointmentId:row.appointmentId,changeType:type,before,after:snap(row),revision:row.revision,changedByUserId:actor,changedAtUtc:utc});}
 const contact=(note='與家長確認幼兒語言、互動及評估安排，提醒攜帶相關資料。')=>({contactRecordId:guid(),caseId:id,contactDate:'2026-12-09',contactTime:'10:00',contactMethod:'PHONE',contactTarget:'PRIMARY_CONTACT',contactResult:'CONTACTED',note,...audit});
 function appointment(status='SCHEDULED',date='2026-12-18'){
  const row={appointmentId:guid(),caseId:id,assessmentDate:date,assessmentTime:'09:30',assessmentType:'INITIAL',note:'攜帶兒童健康手冊及既有評估資料',status:'SCHEDULED',revision:1,...audit,history:[]};history(row,null,'CREATED');
  const before=snap(row);row.assessmentType='FOLLOW_UP';row.revision++;history(row,before,'UPDATED');
  if(status==='CANCELLED'){const old=snap(row);row.status=status;row.revision++;history(row,old,'CANCELLED');}return row;
 }
 const todo=(name='確認早療評估安排',status='PENDING',dueDate='2026-12-01',priority='HIGH')=>({followUpTaskId:guid(),caseId:id,taskName:name,taskType:'APPOINTMENT',dueDate,priority,status,note:'確認家長可配合的時間',sourceContactRecordId:null,revision:1,...audit});
 if(!options.empty){contacts.push(contact());appointments.push(appointment());todos.push(todo(),todo('提醒家長完成表單','PENDING','2026-12-18','NORMAL'),todo('完成首次聯繫','COMPLETED','2026-12-02','NORMAL'),todo('原聯絡安排','CANCELLED','2026-12-03','NORMAL'));
  todos[1].taskType='FORM';todos[2].taskType=todos[3].taskType='CONTACT';
 }
 if(options.long){for(let i=0;i<21;i++){contacts.push(contact('分頁紀錄 '+i));todos.push(todo('後續待辦 '+i,'PENDING','2026-12-18','NORMAL'));appointments.push(appointment('CANCELLED','2026-11-01'));}contacts[0].note='長內容'.repeat(120);todos[0].taskName='長'.repeat(100);todos[0].note='長備註'.repeat(150);}
 if(options.activeOutsidePage){for(let i=0;i<21;i++)appointments.push(appointment('CANCELLED','2099-12-18'));appointments.sort((a,b)=>b.assessmentDate.localeCompare(a.assessmentDate));}
 const statusHistory=[['NEW','TO_CONTACT'],['TO_CONTACT','APPOINTED'],['APPOINTED','WAITING_FORM']].map(([oldStatus,newStatus])=>({historyId:guid(),caseId:id,oldStatus,newStatus,changedAtUtc:utc,triggerSource:'MANUAL',reason:'已確認流程安排'}));
 if(options.empty)statusHistory.length=0;
 const respond=f.respond;
 function result(status,body={}){return {status,body:structuredClone(body)};}
 function page(rows,query){const n=+(query.get('page')||1),size=+(query.get('pageSize')||20);return rows.slice((n-1)*size,n*size);}
 f.respond=(pathname,method='GET',body=null,query=new URLSearchParams())=>{
  calls.push({pathname,method,body,query:Object.fromEntries(query)});
  if(pathname.endsWith('/invitation-eligibility'))return result(200,{canIssue:false,reason:'ALREADY_BOUND',activeInvitationExpiresAtUtc:null});
  if(pathname.endsWith('/appointments/current')){const row=appointments.filter(r=>r.status==='SCHEDULED').sort((a,b)=>(a.assessmentDate+a.assessmentTime).localeCompare(b.assessmentDate+b.assessmentTime))[0];return result(200,{appointment:row?Object.fromEntries(['appointmentId','assessmentDate','assessmentTime','assessmentType','status','revision'].map(k=>[k,row[k]])):null});}

  if(pathname==='/api/auth/csrf')return result(200,{requestToken:'synthetic-tracking-csrf'});
  if(pathname.includes('/api/cases/')&&!pathname.startsWith('/api/cases/'+id))return result(404);
  if(pathname.endsWith('/status-history')){const n=+(query.get('page')||1),pageSize=+(query.get('pageSize')||10);return result(200,{caseId:id,page:n,pageSize,totalCount:statusHistory.length,items:page(statusHistory,query)});}
  if(pathname.endsWith('/status'))return result(403); // No status writes in this acceptance surface.
  const kind=['contact-records','appointments','follow-up-tasks'].find(x=>pathname.includes('/'+x));
  if(!kind)return respond(pathname,method);
  if(method==='GET'){
   if(readFailures[kind])return result(readFailures[kind]);
   const rows=kind==='contact-records'?contacts:kind==='appointments'?appointments:todos.map(r=>({...r,isOverdue:r.status==='PENDING'&&r.dueDate<today}));return result(200,page(rows,query));
  }
  if(options.role&&options.role!=='CASE_MANAGER'||options.write===false)return result(403);
  if(failures[kind])return result(failures[kind]);
  if(kind==='contact-records'){
   if(method!=='POST')return result(405);const row={...body,contactRecordId:guid(),caseId:id,...audit};contacts.unshift(row);return result(201,row);
  }
  if(kind==='appointments'){
   if(method==='POST'&&pathname.endsWith('/appointments')){
    if(appointments.some(r=>r.status==='SCHEDULED'))return result(409);
    const row={...body,appointmentId:guid(),caseId:id,status:'SCHEDULED',revision:1,...audit,history:[]};history(row,null,'CREATED');appointments.unshift(row);return result(201,row);
   }
   const row=appointments.find(r=>pathname.includes(r.appointmentId));if(!row)return result(404);if(row.status!=='SCHEDULED'||body.expectedRevision!==row.revision)return result(409);
   const before=snap(row);if(method==='PUT'){const {expectedRevision,...fields}=body;Object.assign(row,fields);}else if(pathname.endsWith('/cancel'))row.status='CANCELLED';else return result(400);
   row.revision++;history(row,before,row.status==='CANCELLED'?'CANCELLED':'UPDATED');return result(200,row);
  }
  if(method==='POST'&&pathname.endsWith('/follow-up-tasks')){
   if(body.sourceContactRecordId){const c=contacts.find(r=>r.contactRecordId===body.sourceContactRecordId);if(!c)return result(404);if(!['NO_ANSWER','NEEDS_FOLLOW_UP'].includes(c.contactResult)||body.taskType!=='CONTACT')return result(400);if(todos.some(r=>r.sourceContactRecordId===body.sourceContactRecordId))return result(409);}
   const row={...body,followUpTaskId:guid(),caseId:id,status:'PENDING',revision:1,...audit};todos.unshift(row);return result(201,{...row,isOverdue:false});
  }
  const row=todos.find(r=>pathname.includes(r.followUpTaskId));if(!row)return result(404);if(row.status!=='PENDING'||body.expectedRevision!==row.revision)return result(409);
  if(method==='PUT'){const {expectedRevision,...fields}=body;if(row.sourceContactRecordId&&body.taskType!=='CONTACT')return result(400);Object.assign(row,fields);}else if(pathname.endsWith('/complete'))row.status='COMPLETED';else if(pathname.endsWith('/cancel'))row.status='CANCELLED';else return result(400);
  row.revision++;return result(200,{...row,isOverdue:row.status==='PENDING'&&row.dueDate<today});
 };
 return {...f,contacts,appointments,todos,calls,statusHistory,concurrentAppointment(row){const before=snap(row);row.revision++;history(row,before,'UPDATED');},fail:(kind,status)=>failures[kind]=status,failRead:(kind,status)=>readFailures[kind]=status};
}
module.exports={create};
