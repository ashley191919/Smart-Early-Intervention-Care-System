'use strict';
// Isolated browser contract checks: intercepted .invalid HTTPS origin, synthetic data only.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright');
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot');
const {contactRecord}=require('./MedicalPrimaryContactFixtures.cjs'),{tasks:baseTasks,completion}=require('./MedicalTaskFixtures.cjs');
const {audit}=require('./MedicalOperationFixture.cjs');
const all=['case.read','case.update','case.contact_record.read','case.contact_record.create','case.appointment.read','case.appointment.write','case.follow_up_task.read','case.follow_up_task.write','case.status_history.read','case.status.update','questionnaire.result.read','form.export'];
const id=baseTasks[0].caseId,version=baseTasks[0].questionnaireVersionId,base='https://medical-wiring.invalid';
let passed=0;
const check=(condition,label)=>{assert.ok(condition,label);passed++;};
async function fixture(browser,viewport,permissions=all,role='CASE_MANAGER'){
 const context=await browser.newContext({viewport,acceptDownloads:true});const page=await context.newPage();
 let record=contactRecord('contact'),binding='UNBOUND',editStatus=200,sequence=10,contacts=[],appointments=[],todos=[],history=[];
 const tasks=structuredClone(baseTasks);tasks[1].taskStatus='SUBMITTED';tasks[1].submittedAtUtc=tasks[2].submittedAtUtc;
 const calls=[],errors=[];page.on('pageerror',e=>errors.push(e.message));
 const guid=()=>`70000000-0000-4000-8000-${String(++sequence).padStart(12,'0')}`;
 const snapshot=r=>Object.fromEntries(['appointmentId','caseId','assessmentDate','assessmentTime','assessmentType','note','status','revision'].map(k=>[k,r[k]]));
 await page.route('**/*',async route=>{
  const req=route.request(),url=new URL(req.url()),p=url.pathname,method=req.method(),body=req.postDataJSON();
  if(url.origin!==base)return route.abort();
  const json=(v,status=200,headers={})=>route.fulfill({status,headers:{'Content-Type':'application/json',...headers},body:JSON.stringify(v)});
  if(p.startsWith('/api/')){
   calls.push({p,method,body,headers:req.headers()});
   if(!['GET','HEAD'].includes(method)&&p!='/api/auth/logout')assert.equal(req.headers()['x-earlycare-csrf'],'isolated-csrf');
   if(p==='/api/auth/me')return json({userId:audit.createdByUserId,username:'隔離驗收',role,permissions});
   if(p==='/api/auth/csrf')return json({requestToken:'isolated-csrf'});
   if(p==='/api/auth/logout')return route.fulfill({status:204});
   if(p===`/api/cases/${id}`){if(method==='PUT'){if(editStatus!==200)return json({code:'REVISION_CONFLICT'},editStatus);assert.equal(Object.hasOwn(body,'nationalId'),false);record={...record,...body,revision:record.revision+1};}return json(record);}
   if(p.endsWith('/parent-binding-status'))return json({caseId:id,primaryGuardianId:binding==='NO_PRIMARY_CONTACT'?null:record.primaryContact.guardianId,bindingStatus:binding});
   if(p.endsWith('/invitations'))return json({invitationId:guid(),invitationCode:'ABCDEF0123456789ABCDEF0123456789',expiresAtUtc:new Date(Date.now()+3600000).toISOString()});
   if(p.endsWith('/questionnaire-versions'))return json([{title:'歷史測試表單',versions:[{questionnaireVersionId:version,respondentRole:'TEACHER',versionNumber:'1',versionStatus:'PUBLISHED'}]}]);
   if(p.endsWith('/tasks/completion'))return json(completion);
   if(p.endsWith('/tasks')){if(method==='POST'){const t={...tasks[0],...body,taskId:guid(),taskStatus:'PENDING',submittedAtUtc:null};tasks.push(t);return json(t,201,{Location:`/api/cases/${id}/tasks`});}return json(tasks);}
   if(/\/(parent|teacher)-result(\/definition)?$/.test(p)){
    const taskId=p.split('/')[5],result={caseId:id,taskId,responseId:guid(),questionnaireVersionId:version,submittedAtUtc:'2026-12-01T00:00:00Z',answers:[{questionId:'Q1',optionValue:'2'}]};
    result.responseId='80000000-0000-4000-8000-000000000001';
    return json(p.endsWith('/definition')?{...result,definitionSnapshot:{title:'歷史提交題目',versionNumber:'old',questions:[{questionId:'Q1',text:'當時的題目文字',section:'歷史分區',type:'singleChoice',options:[{value:'2',label:'當時選項'}]},{questionId:'Q2',text:'未填文字',type:'text'}]}}:result);
   }
   if(p.endsWith('/export.xlsx'))return route.fulfill({status:200,headers:{'Content-Type':'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet','Content-Disposition':'attachment; filename="CASE_TEST_FORM.xlsx"'},body:Buffer.from([80,75,3,4,1])});
   if(p.endsWith('/contact-records')){if(method==='POST'){const row={...body,contactRecordId:guid(),caseId:id,...audit};contacts.unshift(row);return json(row,201);}return json(contacts);}
   if(p.endsWith('/status-history'))return json({caseId:id,page:1,pageSize:10,totalCount:history.length,items:history});
   if(p.endsWith('/status')){const h={caseId:id,historyId:guid(),oldStatus:record.caseStatus,newStatus:body.newStatus,changedAtUtc:audit.updatedAtUtc,reason:body.reason,triggerSource:'MANUAL'};record.caseStatus=body.newStatus;history.unshift(h);return json(h);}
   if(p.includes('/appointments')){
    if(method==='GET')return json(appointments);
    let row=appointments.find(r=>p.includes(r.appointmentId)),before=row?snapshot(row):null;
    if(!row){row={...body,appointmentId:guid(),caseId:id,status:'SCHEDULED',revision:1,...audit,history:[]};appointments.unshift(row);}else{const {expectedRevision,...fields}=body;Object.assign(row,fields);row.revision++;if(p.endsWith('/cancel'))row.status='CANCELLED';}
    row.history.push({changeId:guid(),appointmentId:row.appointmentId,changeType:before?(p.endsWith('/cancel')?'CANCELLED':'UPDATED'):'CREATED',before,after:snapshot(row),revision:row.revision,changedByUserId:audit.createdByUserId,changedAtUtc:audit.updatedAtUtc});return json(row,before?200:201);
   }
   if(p.includes('/follow-up-tasks')){
    if(method==='GET')return json(todos);
    let row=todos.find(r=>p.includes(r.followUpTaskId));if(!row){row={...body,followUpTaskId:guid(),caseId:id,status:'PENDING',revision:1,...audit,isOverdue:false};todos.unshift(row);return json(row,201);}
    const {expectedRevision,...fields}=body;Object.assign(row,fields);row.revision++;if(p.endsWith('/complete'))row.status='COMPLETED';if(p.endsWith('/cancel'))row.status='CANCELLED';return json(row);
   }
   return json({code:'NOT_FOUND'},404);
  }
  try{const file=path.resolve(root,'.'+p);if(!file.startsWith(root+path.sep))throw Error();const data=await fs.readFile(file);const type={'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png','.woff2':'font/woff2'}[path.extname(file)]||'application/octet-stream';return route.fulfill({contentType:type,body:data});}catch{return route.fulfill({status:404});}
 });
 const go=async name=>{await page.goto(base+'/'+name);await page.waitForFunction(()=>window.StaffAuth?.getCurrentUser());};
 return {context,page,calls,errors,go,tasks,setBinding:v=>binding=v,setEditStatus:v=>editStatus=v};
}
async function bounds(page,dialog){
 const dimensions=await page.evaluate(()=>({width:innerWidth,height:innerHeight,scroll:document.documentElement.scrollWidth}));check(dimensions.scroll<=dimensions.width,'no horizontal document overflow');
 if(dialog){const r=await page.locator(dialog).boundingBox();check(r.x>=0&&r.y>=0&&r.x+r.width<=dimensions.width+1&&r.y+r.height<=dimensions.height+1,'dialog inside viewport');}
}
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.MEDICAL_BROWSER_EXE||'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true});
 try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}]){
  const f=await fixture(browser,viewport),{page,calls}=f;
  await f.go(`case-detail.html?source=api&caseId=${id}`);
  await page.getByText('尚未綁定',{exact:true}).waitFor();await bounds(page);
  await page.screenshot({path:path.join(process.env.TEMP||'.','medical-wiring-'+viewport.width+'-detail.png')});
  check(!calls.some(c=>c.p.endsWith('/invitations')),'no automatic invitation');
  await page.getByRole('button',{name:'產生邀請碼',exact:true}).click();await page.getByText('ABCDEF0123456789ABCDEF0123456789',{exact:true}).waitFor();
  check(await page.getByText('尚未綁定',{exact:true}).isVisible(),'issue never implies bound');
  f.setBinding('BOUND');await page.evaluate(()=>window.dispatchEvent(new Event('focus')));await page.getByText('已綁定',{exact:true}).waitFor();
  check(!(await page.content()).includes('ABCDEF0123456789ABCDEF0123456789'),'bound clears code');
  f.setBinding('NO_PRIMARY_CONTACT');await page.evaluate(()=>window.dispatchEvent(new Event('focus')));await page.getByText('無主要聯絡人',{exact:true}).waitFor();
  await page.getByRole('tab',{name:'追蹤紀錄'}).click();await page.getByRole('button',{name:'新增聯絡紀錄',exact:true}).click();await bounds(page,'#contact-modal');
  await page.locator('#contactDate').fill('2026-12-07');await page.locator('#contactTime').fill('10:30');await page.locator('#contactMethod').selectOption('phone');await page.locator('#contactTarget').selectOption('primary-contact');await page.locator('#contactResult').selectOption('no-answer');await page.locator('#contactNote').fill('隔離測試聯絡紀錄');await page.locator('#contact-form [type=submit]').click();
  await page.getByText('隔離測試聯絡紀錄',{exact:true}).waitFor();
  await page.getByRole('button',{name:'建立聯絡待辦'}).click();await bounds(page,'#case-todo-modal');await page.locator('#caseTodoName').fill('來源聯絡待辦');await page.locator('#caseTodoDueDate').fill('2099-12-07');await page.locator('#caseTodoPriority').selectOption('normal');await page.locator('#case-todo-save').click();await page.locator('#case-todo-list').getByText(/來源聯絡待辦/).waitFor();
  check(calls.some(c=>c.method==='POST'&&c.p.endsWith('/follow-up-tasks')&&c.body.sourceContactRecordId),'source linked');
  await page.locator('#case-todo-list').getByRole('button',{name:'完成',exact:true}).click();await bounds(page,'#case-todo-confirm-modal');await page.locator('#case-todo-confirm-save').click();await page.locator('#case-todo-list').getByText(/已完成/).waitFor();
  await page.locator('#add-appointment').click();await bounds(page,'#appointment-modal');await page.locator('#assessmentDate').fill('2099-12-07');await page.locator('#assessmentTime').fill('09:00');await page.locator('#assessmentType').selectOption('initial');await page.locator('#appointment-save').click();await page.locator('#appointment-date').getByText('2099-12-07',{exact:true}).waitFor();
  await page.locator('#edit-appointment').click();await page.locator('#assessmentTime').fill('10:00');await page.locator('#appointment-save').click();await page.locator('#appointment-time').getByText('10:00',{exact:true}).waitFor();
  await page.locator('#cancel-appointment').click();await bounds(page,'#appointment-cancel-modal');await page.locator('#appointment-cancel-confirm').click();await page.locator('#appointment-inactive-note').waitFor();check(await page.locator('#appointment-info .detail-tracking-badge').innerText()==='已取消','cancelled appointment badge');
  await page.getByRole('button',{name:'更新狀態',exact:true}).click();await page.getByText('目前狀態：待聯繫',{exact:true}).waitFor();
  await page.getByRole('tab',{name:'表單紀錄'}).click();await page.getByRole('link',{name:'查看結果'}).first().waitFor();await bounds(page);
  check(await page.getByRole('link',{name:'查看結果'}).count()===2,'parent and teacher result links');
  for(let i=0;i<2;i++){const download=page.waitForEvent('download');await page.getByRole('button',{name:'下載 Excel',exact:true}).nth(i).click();check((await download).suggestedFilename()==='CASE_TEST_FORM.xlsx','server filename preserved');}
  await page.getByRole('link',{name:'查看結果'}).first().click();await page.getByText('當時選項',{exact:true}).waitFor();await page.getByText('未填答',{exact:true}).waitFor();await bounds(page);
  await page.screenshot({path:path.join(process.env.TEMP||'.','medical-wiring-'+viewport.width+'-result.png')});
  await f.go(`response-detail.html?source=api&caseId=${id}&taskId=${f.tasks[1].taskId}`);await page.getByText('當時選項',{exact:true}).waitFor();check(calls.some(c=>c.p.endsWith('/teacher-result/definition')),'teacher historical definition read');
  await f.go(`case-edit.html?source=api&caseId=${id}`);await page.locator('#childName:enabled').waitFor();check(await page.locator('#nationalId').isDisabled(),'identifier read only');await page.locator('#childName').fill('隔離更新姓名');await page.locator('#address').fill('');await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:'變更已由服務確認'}).waitFor();check(calls.filter(c=>c.p===`/api/cases/${id}`).at(-1).method==='GET','edit fresh GET');await bounds(page);
  await page.getByRole('button',{name:'重新載入個案'}).click();await page.locator('#childName:enabled').waitFor();f.setEditStatus(409);await page.locator('#edit-case-submit').click();await page.locator('#case-edit-feedback').filter({hasText:'資料已更新'}).waitFor();check(await page.locator('#childName').inputValue()==='隔離更新姓名','conflict retains input');
  await f.go(`form-assign.html?source=api&caseId=${id}`);await page.getByRole('combobox',{name:'表單版本'}).selectOption(version);await page.getByRole('button',{name:'確認指派'}).click();await page.getByText('問卷已指派。',{exact:true}).waitFor();check(calls.filter(c=>c.p.endsWith('/tasks')).at(-1).method==='GET','assignment fresh GET');await bounds(page);
  await page.goto(base+'/staff-login.html');await page.locator('#open-staff-faq').click();await bounds(page,'#staff-faq-dialog');check(await page.locator('#staff-faq-dialog h3').count()===6||await page.locator('#staff-faq-dialog li').count()===6,'FAQ six entries');
  check(f.errors.length===0,'no page errors: '+f.errors.join(';'));await page.setViewportSize({width:1280,height:720});await f.context.close();
 }
 for(const permissions of [all.filter(p=>p!=='form.export'),all.filter(p=>p!=='questionnaire.result.read'),[]]){
  const f=await fixture(browser,{width:1440,height:900},permissions);await f.go(`case-detail.html?source=api&caseId=${id}`);await f.page.getByRole('tab',{name:'表單紀錄'}).click();await f.page.getByRole('heading',{name:'已指派表單紀錄'}).waitFor();await f.page.waitForFunction(()=>document.querySelector('.medical-api-task-table'));
  check(await f.page.getByRole('button',{name:'下載 Excel',exact:true}).count()===(permissions.includes('form.export')?2:0),'export permission independent');check(await f.page.getByRole('link',{name:'查看結果'}).count()===(permissions.includes('questionnaire.result.read')?2:0),'read permission independent');
  check(!f.calls.some(c=>c.p.endsWith('/export.xlsx')),'no automatic downloads');
  if(permissions.includes('form.export')&&!permissions.includes('questionnaire.result.read')){
   const downloaded=f.page.waitForEvent('download');await f.page.getByRole('button',{name:'下載 Excel',exact:true}).first().click();await downloaded;
   check(!f.calls.some(c=>/-(?:result)(?:\/definition)?$/.test(c.p)),'export-only user never reads answers');
  }
  if(!permissions.includes('questionnaire.result.read')){
   const before=f.calls.length;await f.go(`response-detail.html?source=api&caseId=${id}&taskId=${f.tasks[1].taskId}`);await f.page.getByText('您沒有查閱此填答結果的權限。',{exact:true}).waitFor();
   check(!f.calls.slice(before).some(c=>c.p.endsWith('/teacher-result')),'direct URL without result permission blocked');
  }
  await f.context.close();
 }
 const empty=await fixture(browser,{width:390,height:844});await empty.go(`case-detail-empty.html?source=api&caseId=${id}`);
 await empty.page.getByRole('tab',{name:'追蹤紀錄'}).click();await empty.page.getByRole('button',{name:'新增聯絡紀錄',exact:true}).waitFor();
 check(await empty.page.locator('#detail-contact-timeline').evaluate(e=>!e.hidden),'legacy empty entry has visible formal timeline');check(await empty.page.locator('#appointment-date').count()===1,'legacy empty entry preserves appointment fields');
 check(!/Demo|示範|試做/.test(await empty.page.locator('#case-api-panel-1').innerText()),'formal tracking has no demo notices');check(empty.errors.length===0,'legacy empty entry no page errors');await empty.context.close();
 const staff=await fixture(browser,{width:1440,height:900},all,'MEDICAL_STAFF');
 await staff.go(`case-detail.html?source=api&caseId=${id}`);await staff.page.getByRole('tab',{name:'追蹤紀錄'}).click();
 await staff.page.getByText('目前狀態：新建',{exact:true}).waitFor();
 for(const selector of ['#add-contact-record','#add-appointment','#case-todo-add'])check(await staff.page.locator(selector).isDisabled(),'medical staff cannot manage tracking');
 check(await staff.page.getByRole('button',{name:'更新狀態',exact:true}).isDisabled(),'medical staff cannot change case status');
 check(await staff.page.getByRole('link',{name:'編輯個案',exact:true}).count()===0,'medical staff no edit entry');
 check(!staff.calls.some(c=>c.method!=='GET'),'medical staff no writes');check(staff.errors.length===0,'medical staff no page errors');await staff.context.close();
 console.log(JSON.stringify({passed,viewports:['1440x900','390x844'],database:'none',origin:base}));
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
