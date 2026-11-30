// Explicit opt-in local fixture check: node tests/ParentDraftBrowserCheck.cjs
// Add --submit for submission/receipts, or --journey --viewport=390x844 for the full flow. Start a fresh disposable fixture for each mode.
// Requires the disposable ParentV53Harness --serve at 127.0.0.1:5185.
// Uses installed Chrome, a fresh TEMP profile, and actual HTTP/UI; no real patient data.
const {spawn}=require('node:child_process');const fs=require('node:fs');const os=require('node:os');const path=require('node:path');const assert=require('node:assert/strict');
(async()=>{
 const journeyMode=process.argv.includes('--journey');
 const viewport=(process.argv.find(a=>a.startsWith('--viewport='))?.split('=')[1]??'1440x900');
 assert(['1440x900','390x844','768x1024'].includes(viewport),'Use an approved viewport');
 const [journeyWidth,journeyHeight]=viewport.split('x').map(Number);
 const evidence=[];const journeyApi=[];let heldJourneySubmit=null,holdJourneySubmit=false,journeyPosts=0;
 const out=fs.mkdtempSync(path.join(os.tmpdir(),'earlycare-step7-browser-'));
 const chrome=process.env.EARLYCARE_TEST_CHROME||'C:/Program Files/Google/Chrome/Application/chrome.exe';
 assert(fs.existsSync(chrome),'Installed Chrome required');
 const browser=spawn(chrome,['--headless=new','--remote-debugging-port=0','--user-data-dir='+path.join(out,'profile'),'--no-first-run','--no-default-browser-check','about:blank'],{windowsHide:true,stdio:['ignore','ignore','pipe']});
 const submitMode=process.argv.includes('--submit');
 const accessMode=process.argv.includes('--access-errors');
 let dropSubmit=false,pausedSubmit=null,summaryFailure=false;const submitRequests=[];
 let socket,endpoint='',session,sequence=0,pass=0,inject=null,gets=0,puts=0;const pending=new Map();
 const check=(condition,label)=>{assert(condition,label);pass++;evidence.push({label,result:'PASS'});};
 const pause=ms=>new Promise(r=>setTimeout(r,ms));
 async function wait(condition,label){for(let n=0;n<150;n++){if(await condition())return;await pause(100);}throw Error('Timed out: '+label);}
 try{
  browser.stderr.on('data',chunk=>{const m=String(chunk).match(/DevTools listening on (ws:\/\/[^\s]+)/);if(m)endpoint=m[1];});
  await wait(()=>endpoint,'Chrome debugging endpoint');
  socket=new WebSocket(endpoint);await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject;});
  function send(method,params={},sessionId=session){return new Promise((resolve,reject)=>{const id=++sequence;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params,...(sessionId?{sessionId}:{})}));});}
  socket.onmessage=async event=>{
   const data=JSON.parse(event.data);
   if(data.id){const p=pending.get(data.id);if(p){pending.delete(data.id);data.error?p.reject(Error(JSON.stringify(data.error))):p.resolve(data.result);}return;}
   if(journeyMode&&data.method==='Network.requestWillBeSent'){
    const {request}=data.params;const url=new URL(request.url);if(url.pathname.startsWith('/api/parent/'))journeyApi.push({method:request.method,path:url.pathname});
   }
   if(data.method==='Fetch.requestPaused'){
    const {requestId,request}=data.params;
    try{
     if(journeyMode&&request.method==='POST'&&request.url.endsWith('/submit')){journeyPosts++;if(holdJourneySubmit){holdJourneySubmit=false;heldJourneySubmit=requestId;return;}}
     if(submitMode&&request.url.endsWith('/submit')){
      if(data.params.responseStatusCode){if(dropSubmit){dropSubmit=false;pausedSubmit=requestId;return;}await send('Fetch.continueRequest',{requestId});return;}
      submitRequests.push({body:request.postData,key:Object.entries(request.headers).find(([key])=>key.toLowerCase()==='idempotency-key')?.[1]});
     }
     if(submitMode&&request.method==='GET'&&request.url.includes('/api/parent/cases/')&&request.url.endsWith('/tasks')&&summaryFailure){summaryFailure=false;await send('Fetch.fulfillRequest',{requestId,responseCode:503,responseHeaders:[{name:'Content-Type',value:'application/json'}],body:Buffer.from(JSON.stringify({code:'SERVICE_UNAVAILABLE',message:'合成清單刷新失敗'})).toString('base64')});return;}
     if(request.method==='GET')gets++;if(request.method==='PUT')puts++;
     if(request.method==='PUT'&&inject){const fault=inject;inject=null;await send('Fetch.fulfillRequest',{requestId,responseCode:fault.status,responseHeaders:[{name:'Content-Type',value:'application/json'}],body:Buffer.from(JSON.stringify({code:fault.code,message:'合成錯誤情境'})).toString('base64')});}
     else await send('Fetch.continueRequest',{requestId});
    }catch(e){for(const p of pending.values())p.reject(e);}
   }
  };
  const target=await send('Target.createTarget',{url:'about:blank'},null);
  session=(await send('Target.attachToTarget',{targetId:target.targetId,flatten:true},null)).sessionId;
  const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.text+': '+r.result.description);return r.result.value;};
  async function reloadPage(){
   await evaluate(`window.__parentAcceptanceReloadPending=true`);
   await send('Page.reload',{ignoreCache:true});
   await wait(()=>evaluate(`!window.__parentAcceptanceReloadPending&&document.readyState==='complete'`),'fresh document after reload');
  }
  const click=selector=>evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
  const fill=(name,value)=>evaluate(`(()=>{const el=document.querySelector('.parent-answer-form [name="${name}"]');el.value=${JSON.stringify(value)};el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));})()`);
  const field=name=>evaluate(`document.querySelector('.parent-answer-form [name="${name}"]').value`);
  if(journeyMode)await send('Network.enable');
  await send('Emulation.setDeviceMetricsOverride',{width:journeyMode?journeyWidth:1440,height:journeyMode?journeyHeight:900,deviceScaleFactor:1,mobile:journeyMode&&journeyWidth<1000});
  await send('Page.navigate',{url:'http://127.0.0.1:5185/fixture-login'});
  await wait(()=>evaluate(`!!document.querySelector('.parent-entry-consent input[name="dataUse"]')||!!document.querySelector('[data-parent-task]')`),'server consent or existing authorized task');
  async function journeyMeasure(label,dialogSelector,selectors=[]){
   const geometry=await evaluate(`(()=>{const m=${dialogSelector?`document.querySelector(${JSON.stringify(dialogSelector)})`:'null'},r=m?.getBoundingClientRect();return {width:innerWidth,height:innerHeight,overflow:document.documentElement.scrollWidth>innerWidth,dialogOverflow:m?m.scrollWidth>m.clientWidth+1:false,bounds:!r||(r.x>=0&&r.y>=0&&r.right<=innerWidth+1&&r.bottom<=innerHeight+1)};})()`);
   check(geometry.width===journeyWidth&&geometry.height===journeyHeight,'exact viewport '+label);
   check(!geometry.overflow&&!geometry.dialogOverflow,'no horizontal overflow '+label);
   check(geometry.bounds,'dialog bounds '+label);
   for(const selector of selectors){
    const target=await evaluate(`(()=>{const el=document.querySelector(${JSON.stringify(selector)});el.scrollIntoView({block:'center'});const r=el.getBoundingClientRect();return {reachable:r.x>=0&&r.y>=0&&r.right<=innerWidth+1&&r.bottom<=innerHeight+1,width:r.width,height:r.height};})()`);
    check(target.reachable,'reachable '+label+' '+selector);check(target.width>=43.5&&target.height>=43.5,'44px touch target '+label+' '+selector);
   }
   const shot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(out,`journey-${viewport}-${label}.png`),Buffer.from(shot.data,'base64'));
  }
  async function tasksPage(){
   if(journeyWidth<=800){await click('.role-mobile-toggle');check(await evaluate(`document.querySelector('.role-mobile-toggle').getAttribute('aria-expanded')==='true'`),'mobile menu opens');}
   await click('[data-page="tasks"]');await wait(()=>evaluate(`document.querySelector('#page-title').textContent==='我的問卷'&&!!document.querySelector('[data-parent-task]')`),'task navigation');
   if(journeyWidth<=800)check(await evaluate(`document.querySelector('.role-mobile-toggle').getAttribute('aria-expanded')==='false'`),'mobile menu closes after navigation');
  }
  if(journeyMode){
   check(await evaluate(`!!document.querySelector('.parent-entry-consent input[name="dataUse"]')`),'fresh server consent is required');
   check(!journeyApi.some(r=>!r.path.startsWith('/api/parent/consent')&&!r.path.startsWith('/api/parent/auth')),'no protected HTTP data before consent');
   check(await evaluate(`document.querySelector('.parent-entry-consent button[type="submit"]').disabled`),'data-use consent mandatory before entry');
   await journeyMeasure('consent','.parent-entry-consent',['.parent-entry-consent button[type="submit"]']);
  }
  if(await evaluate(`!!document.querySelector('.parent-entry-consent input[name="dataUse"]')`)){
   await click('.parent-entry-consent input[name="dataUse"]');if(journeyMode)await click('.parent-entry-consent input[name="teacher"][value="DECLINED"]');
   await click('.parent-entry-consent button[type="submit"]');
  }
  await wait(()=>evaluate(`!!document.querySelector('[data-parent-task]')`),'parent task');
  if(journeyMode)await tasksPage();
  await click('[data-parent-task]');await wait(()=>evaluate(`!!document.querySelector('.parent-answer-form')`),'draft form');
  if(journeyMode){

  const ownApi=async route=>evaluate(`(async()=>{const r=await fetch(${JSON.stringify(route)},{headers:{Authorization:'Bearer '+EarlyCareParentSession.token()},cache:'no-store'});if(!r.ok)throw new Error('Synthetic API denied '+r.status);return await r.json();})()`);
  const context=await ownApi('/api/parent/consent/context');check(context.targets[0].teacherParticipation==='DECLINED'&&context.targets[0].dataUseDecision==='AGREED','server saves teacher refusal without blocking parent');
  const taskId=await evaluate(`document.querySelector('[data-parent-task]').dataset.parentTask`);
  const route='/api/parent/tasks/'+taskId;const source=await ownApi(route+'/questionnaire');
  check(await evaluate(`document.querySelectorAll('.parent-form-question').length`)===source.questions.length,'all assigned questions rendered');
  check(await field('relationship')==='','relationship is not inferred from Guardian');
  check(await evaluate(`JSON.stringify([...document.querySelector('[name="relationship"]').options].filter(o=>o.value).map(o=>o.value))`)==='["FATHER","MOTHER","GRANDPARENT","RELATIVE","OTHER"]','five relationship choices remain available');
  check(await evaluate(`[...document.querySelectorAll('.parent-answer-form input,.parent-answer-form select,.parent-answer-form textarea')].every(e=>e.labels.length>0)`),'all form controls have labels');
  check(await evaluate(`[...document.querySelectorAll('.parent-form-fields input,.parent-form-fields select,.parent-observation textarea')].every(e=>parseFloat(getComputedStyle(e).fontSize)>=14)`),'form text not reduced below 14px');
  await send('Fetch.enable',{patterns:[{urlPattern:'*/api/parent/tasks/*/draft',requestStage:'Request'},{urlPattern:'*/api/parent/tasks/*/submit',requestStage:'Request'}]});
  await click('[data-form-submit]');check(journeyPosts===0,'incomplete form never submits');
  await fill('respondentName','合成祖父母');await fill('relationship','GRANDPARENT');
  await journeyMeasure('partial-draft','#modal',['#close-modal','[data-form-save]']);
  await click('[data-form-save]');await wait(()=>evaluate(`document.querySelector('.parent-form-status').textContent.includes('草稿已保存')&&!document.querySelector('[data-form-save]').disabled`),'partial draft save');
  let saved=await ownApi(route+'/draft');check(saved.answers.length===0&&saved.respondentRelationship==='GRANDPARENT','partial draft and chosen relationship saved via HTTP');
  await click('#modal [data-close-definition]');await reloadPage();
  await wait(()=>evaluate(`!!document.querySelector('.account-summary')`),'page reload');await tasksPage();
  await click('[data-parent-task]');await wait(()=>evaluate(`!!document.querySelector('.parent-answer-form')`),'resume partial draft');
  check(await field('respondentName')==='合成祖父母'&&await field('relationship')==='GRANDPARENT','page reload resumes name and relationship');
  await fill('filledOn','2026-10-22');await click('.parent-answer-form input[type="radio"]');
  await click('#close-modal');await wait(()=>evaluate(`!!document.querySelector('[data-keep]')`),'unsaved leave reminder');
  await journeyMeasure('leave-reminder','dialog[aria-labelledby="account-discard-title"]',['[data-keep]','[data-discard]']);
  check(await evaluate(`document.activeElement===document.querySelector('[data-keep]')`),'safe keep-editing choice initially focused');
  await click('[data-keep]');check(await field('filledOn')==='2026-10-22','keep editing preserves unsaved date');
  inject={status:409,code:'DRAFT_CONFLICT'};await click('[data-form-save]');
  await wait(()=>evaluate(`document.querySelector('[data-form-save]').disabled&&document.querySelector('.parent-form-error').textContent.includes('草稿已更新')`),'revision conflict');
  check(await field('filledOn')==='2026-10-22','conflict retains unsaved input');
  await journeyMeasure('revision-conflict','#modal',['[data-form-reload]','#modal [data-close-definition]']);
  const oldGets=gets;await click('[data-form-reload]');check(gets===oldGets,'reload warns before discarding local changes');await click('[data-form-reload]');
  await wait(()=>field('filledOn').then(v=>v===''),'explicitly reload partial server draft');
  await fill('filledOn','2026-10-22');await click('.parent-answer-form input[type="radio"]');await click('[data-form-save]');
  await wait(()=>evaluate(`document.querySelector('.parent-form-status').textContent.includes('草稿已保存')&&!document.querySelector('[data-form-save]').disabled`),'complete draft saved');
  saved=await ownApi(route+'/draft');check(saved.revision==='2'&&saved.answers.length===1&&saved.respondentRelationship==='GRANDPARENT','server revision advances with saved answer and relationship');
  await fill('observation','暫時保留的輸入');inject={status:503,code:'SERVICE_UNAVAILABLE'};await click('[data-form-save]');
  await wait(()=>evaluate(`document.querySelector('[data-form-save]').disabled&&document.querySelector('.parent-form-error').textContent.includes('無法確認')`),'service failure');
  check(await field('observation')==='暫時保留的輸入','unavailable service does not erase unsaved text');
  await journeyMeasure('unavailable','#modal',['[data-form-reload]','#modal [data-close-definition]']);
  await click('[data-form-reload]');await click('[data-form-reload]');await wait(()=>field('observation').then(v=>v===''),'explicit recovery after unavailable service');
  holdJourneySubmit=true;await click('[data-form-submit]');await wait(()=>heldJourneySubmit,'pending submission');
  check(await evaluate(`document.querySelector('[data-form-submit]').disabled&&document.querySelector('[name="respondentName"]').disabled`),'submission locks form');
  await click('[data-form-submit]');check(journeyPosts===1,'duplicate click cannot issue second submission');
  await send('Fetch.continueRequest',{requestId:heldJourneySubmit});
  await wait(()=>evaluate(`!!document.querySelector('.parent-receipt')&&(!!document.querySelector('[data-parent-task][data-submitted="true"]')||document.querySelector('.account-summary')?.textContent.replace(/\s/g,'').includes('1份已提交'))`),'server-confirmed receipt and completed state');
  await journeyMeasure('receipt','#modal',['#modal [data-close-definition]']);
  const receiptId=await evaluate(`document.querySelector('.parent-receipt .definition-version').textContent.match(/[0-9a-f]{8}-[0-9a-f-]{27}/i)[0]`);
  const receipt=await ownApi(route+'/receipt');check(receipt.responseId===receiptId&&receipt.taskStatus==='SUBMITTED','authorized API receipt matches UI');
  await click('#modal [data-close-definition]');await tasksPage();await click('[data-parent-task][data-submitted="true"]');
  await wait(()=>evaluate(`!!document.querySelector('.parent-receipt')`),'historical receipt');
  check(await evaluate(`document.querySelector('.parent-receipt .definition-version').textContent.includes(${JSON.stringify(receiptId)})`),'history entry reopens the original receipt');
  check(journeyPosts===1,'receipt/history views never submit again');

  await click('#modal [data-close-definition]');
  if(journeyWidth<=800){await click('.role-mobile-toggle');await click('.role-mobile-logout');}
  else{await click('.workspace-user-toggle');await click('.workspace-logout');}
  try{await wait(()=>evaluate(`location.pathname==='/'&&!!document.querySelector('#parent-form')`),'logout returns to parent login');}
  catch(error){
   const diagnostic=await evaluate(`({url:location.href,ready:document.readyState,hasToken:!!sessionStorage.getItem('earlycare.parent.accessToken'),modalOpen:document.querySelector('#modal')?.open,prompt:!!document.querySelector('[data-keep]'),logoutDisabled:document.querySelector('.workspace-logout')?.disabled,currentType:typeof current,saveDraftType:typeof saveDraft})`);
   fs.writeFileSync(path.join(out,'logout-failure.json'),JSON.stringify(diagnostic,null,2));
   const shot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(out,'logout-failure.png'),Buffer.from(shot.data,'base64'));
   console.error(JSON.stringify({artifactDirectory:out,diagnostic}));throw error;
  }
  check(await evaluate(`!sessionStorage.getItem('earlycare.parent.accessToken')`),'logout removes the local parent bearer');
  await send('Page.navigate',{url:'http://127.0.0.1:5185/parent-workspace.html?mode=account'});
  await wait(()=>evaluate(`!!document.querySelector('#page-content [role="alert"]')`),'signed-out protected page rejects access');
  check(await evaluate(`!document.querySelector('[data-parent-task]')&&!document.querySelector('.parent-receipt')&&document.querySelector('#child-select').options.length===0`),'signed-out page clears child task and receipt content');
  await journeyMeasure('signed-out',null,[]);
  // This re-entry is fixture JWT issuance, not a claim of actual Email login.
  await send('Page.navigate',{url:'http://127.0.0.1:5185/fixture-login'});
  await wait(()=>evaluate(`!!document.querySelector('.account-summary')`),'fixture re-entry loads server state');
  await tasksPage();await click('[data-parent-task][data-submitted="true"]');
  await wait(()=>evaluate(`!!document.querySelector('.parent-receipt')`),'receipt after fixture re-entry');
  check(await evaluate(`document.querySelector('.parent-receipt .definition-version').textContent.includes(${JSON.stringify(receiptId)})`),'same-process re-entry preserves original fake receipt');
  check(journeyPosts===1,'re-entry never submits a second response');
  await journeyMeasure('reentered-receipt','#modal',['#modal [data-close-definition]']);

  }else if(submitMode){
  await send('Fetch.enable',{patterns:[{urlPattern:'*/api/parent/tasks/*/submit',requestStage:'Request'},{urlPattern:'*/api/parent/tasks/*/submit',requestStage:'Response'},{urlPattern:'*/api/parent/cases/*/tasks',requestStage:'Request'}]});
  await click('[data-form-submit]');check(submitRequests.length===0,'missing required relationship never POSTs');
  await fill('respondentName','合成提交家長');await fill('filledOn','2026-10-22');await fill('relationship','MOTHER');await click('.parent-answer-form input[type="radio"]');
  await fill('observation','提交與回執隔離驗證');
  dropSubmit=true;await click('[data-form-submit]');await wait(()=>pausedSubmit,'server completed submit before losing response');
  check(await evaluate(`document.querySelector('[data-form-submit]').disabled`),'submit remains disabled while awaiting response');
  await click('[data-form-submit]');check(submitRequests.length===1,'double click produces one POST');
  await send('Fetch.failRequest',{requestId:pausedSubmit,errorReason:'ConnectionClosed'});
  await wait(()=>evaluate(`document.querySelector('[data-form-submit]')?.textContent==='重試原提交'&&!document.querySelector('[data-form-submit]').disabled`),'unknown submission result');
  check(await field('respondentName')==='合成提交家長','unknown submit retains name');
  check(await evaluate(`document.querySelector('[name="respondentName"]').disabled&&document.querySelector('[data-form-save]').disabled&&document.querySelector('[data-form-reload]').disabled`),'unknown result prevents changed payload or draft save');
  async function measure(prefix,selectors){
   for(const [width,height] of [[1440,900],[390,844],[768,1024]]){
    await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<1000});
    const geometry=await evaluate(`(()=>{const m=document.querySelector('#modal'),r=m.getBoundingClientRect();return {width:innerWidth,height:innerHeight,overflow:document.documentElement.scrollWidth>innerWidth,x:r.x,y:r.y,right:r.right,bottom:r.bottom,dialogOverflow:m.scrollWidth>m.clientWidth+1};})()`);
    check(geometry.width===width&&geometry.height===height,'exact '+prefix+' viewport '+width+'x'+height);
    check(!geometry.overflow&&!geometry.dialogOverflow,'no horizontal '+prefix+' overflow '+width+'x'+height);
    check(geometry.x>=0&&geometry.y>=0&&geometry.right<=width+1&&geometry.bottom<=height+1,prefix+' dialog within viewport '+width+'x'+height);
    for(const selector of selectors){
     const visible=await evaluate(`(()=>{const el=document.querySelector(${JSON.stringify(selector)});el.scrollIntoView({block:'center'});const r=el.getBoundingClientRect();return r.top>=0&&r.bottom<=innerHeight&&r.left>=0&&r.right<=innerWidth;})()`);
     check(visible,prefix+' button reachable '+selector+' '+width+'x'+height);
    }
    const shot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(out,`${prefix}-${width}x${height}.png`),Buffer.from(shot.data,'base64'));
   }
  }
  await measure('submit-pending',['[data-form-submit]','[data-form-receipt]']);
  summaryFailure=true;await click('[data-form-submit]');
  await wait(()=>evaluate(`!!document.querySelector('.parent-receipt')&&!document.querySelector('[data-form-refresh-status]').hidden`),'confirmed receipt with summary failure');
  check(submitRequests.length===2,'only explicit retry sends second POST');
  check(submitRequests[0].key&&submitRequests[0].key===submitRequests[1].key,'retry keeps original key');
  check(submitRequests[0].body===submitRequests[1].body,'retry keeps exact serialized body');
  check(await evaluate(`document.querySelector('.parent-receipt').textContent.includes('問卷已提交')&&document.querySelector('.parent-form-error').textContent.includes('提交回執已確認')`),'summary failure cannot erase confirmed submission');
  const receiptId=await evaluate(`document.querySelector('.parent-receipt .definition-version').textContent.match(/[0-9a-f]{8}-[0-9a-f-]{27}/i)[0]`);
  await measure('submit-receipt',['[data-form-refresh-status]','#modal [data-close-definition]']);
  await click('[data-form-refresh-status]');await wait(()=>evaluate(`document.querySelector('[data-form-refresh-status]').hidden`),'refresh completed state');
  check(submitRequests.length===2,'manual refresh does not submit again');
  check(await evaluate(`document.querySelector('.account-summary').textContent.replace(/\s/g,'').includes('1份已提交')`),'server task state drives completion count');
  await send('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});
  await click('#modal [data-close-definition]');await reloadPage();
  await wait(()=>evaluate(`!!document.querySelector('[data-page="tasks"]')&&!!document.querySelector('.account-summary')`),'page reload after submit');
  await click('[data-page="tasks"]');await wait(()=>evaluate(`!!document.querySelector('[data-parent-task][data-submitted="true"]')`),'submitted task from server');
  await click('[data-parent-task][data-submitted="true"]');await wait(()=>evaluate(`!!document.querySelector('.parent-receipt')`),'historical receipt');
  check(await evaluate(`document.querySelector('.parent-receipt .definition-version').textContent.includes(${JSON.stringify(receiptId)})`),'authorized receipt GET returns original response ID');
  check(submitRequests.length===2,'historical receipt lookup sends no new POST');
  }else if(accessMode){
   await send('Fetch.enable',{patterns:[{urlPattern:'*/api/parent/tasks/*/draft',requestStage:'Request'}]});
   for(const status of [403,401]){
    if(status===401){
     await send('Page.navigate',{url:'http://127.0.0.1:5185/fixture-login'});
     await wait(()=>evaluate(`!!document.querySelector('[data-parent-task]')`),'restore fixture before next injected rejection');
     await click('[data-parent-task]');await wait(()=>evaluate(`!!document.querySelector('.parent-answer-form')`),'restore form');
    }
    const previous=puts;await fill('respondentName','合成權限拒絕檢查');inject={status,code:status===403?'FORBIDDEN':'UNAUTHENTICATED'};
    await click('[data-form-save]');
    await wait(()=>evaluate(`!document.querySelector('#modal').open&&!!document.querySelector('#page-content [role="alert"]')`),'access rejection '+status);
    check(puts===previous+1,'one explicit rejected save '+status);
    check(await evaluate(`document.querySelector('#child-select').options.length===0&&!document.querySelector('[data-parent-task]')&&!document.querySelector('.parent-answer-form')`),'rejection clears protected child form and task '+status);
    check(await evaluate(`document.querySelector('#page-content [role="alert"]').textContent.trim().length>0&&!!document.querySelector('a[href="/?role=parent&mode=account"]')`),'rejection presents a recovery message '+status);
    if(status===401)check(await evaluate(`!EarlyCareParentSession.token()`),'401 clears the expired local session');
    const shot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(out,`access-${status}.png`),Buffer.from(shot.data,'base64'));
   }
  }else{
  await fill('respondentName','合成家長草稿');await fill('filledOn','2026-10-22');await fill('relationship','MOTHER');await click('.parent-answer-form input[type="radio"]');
  await fill('observation','只供操作測試');await click('[data-form-save]');
  await wait(()=>evaluate(`document.querySelector('.parent-form-status')?.textContent.includes('草稿已保存')&&!document.querySelector('[data-form-save]').disabled`),'confirmed save');
  check(await field('relationship')==='MOTHER','saved chosen relationship');
  await click('#modal [data-close-definition]');await wait(()=>evaluate(`!document.querySelector('#modal').open`),'clean close');
  await reloadPage();await wait(()=>evaluate(`!!document.querySelector('[data-parent-task]')`),'page reload with server draft');
  await click('[data-parent-task]');await wait(()=>evaluate(`!!document.querySelector('.parent-answer-form')`),'resume form');
  check(await field('respondentName')==='合成家長草稿','resume server draft name');check(await field('relationship')==='MOTHER','resume server relationship');
  check(await evaluate(`document.querySelector('.parent-answer-form input[type="radio"]').checked`),'resume answer');
  await fill('respondentName','尚未儲存的輸入');await click('#modal [data-close-definition]');
  await wait(()=>evaluate(`!!document.querySelector('[data-keep]')`),'discard prompt');await click('[data-keep]');
  check(await field('respondentName')==='尚未儲存的輸入','keep editing retains input');
  await send('Fetch.enable',{patterns:[{urlPattern:'*/api/parent/tasks/*/draft',requestStage:'Request'}]});
  inject={status:409,code:'DRAFT_CONFLICT'};await click('[data-form-save]');
  await wait(()=>evaluate(`document.querySelector('[data-form-save]').disabled&&document.querySelector('.parent-form-error').textContent.includes('草稿已更新')`),'conflict state');
  check(await field('respondentName')==='尚未儲存的輸入','409 preserves input');check(await evaluate(`document.querySelector('[data-form-submit]').disabled&&!document.querySelector('[data-form-reload]').disabled`),'conflict permits only explicit reload');
  let oldGets=gets;await click('[data-form-reload]');check(gets===oldGets,'first reload requires confirmation');
  await fill('respondentName','再次修改後保留');await click('[data-form-reload]');check(gets===oldGets,'editing resets discard confirmation');
  await click('[data-form-reload]');await wait(()=>field('respondentName').then(v=>v==='合成家長草稿'),'explicit reload');
  check(gets===oldGets+1,'explicit reload makes one GET');
  inject={status:503,code:'SERVICE_UNAVAILABLE'};await fill('respondentName','斷線保留');await click('[data-form-save]');
  await wait(()=>evaluate(`document.querySelector('[data-form-save]').disabled&&document.querySelector('.parent-form-error').textContent.includes('無法確認')`),'unconfirmed save');
  check(await field('respondentName')==='斷線保留','503 retains input');const originalPuts=puts;await click('[data-form-save]');check(puts===originalPuts,'no automatic or duplicate retry after uncertainty');
  for(const [width,height] of [[1440,900],[390,844],[768,1024]]){
   await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<1000});
   const geometry=await evaluate(`(()=>{const m=document.querySelector('#modal'),r=m.getBoundingClientRect();return {width:innerWidth,height:innerHeight,overflow:document.documentElement.scrollWidth>innerWidth,x:r.x,y:r.y,right:r.right,bottom:r.bottom,dialogOverflow:m.scrollWidth>m.clientWidth+1};})()`);
   check(geometry.width===width&&geometry.height===height,'exact viewport '+width+'x'+height);
   check(!geometry.overflow&&!geometry.dialogOverflow,'no horizontal overflow '+width+'x'+height);
   check(geometry.x>=0&&geometry.y>=0&&geometry.right<=width+1&&geometry.bottom<=height+1,'dialog within viewport '+width+'x'+height);
   for(const selector of ['[data-form-save]','[data-form-reload]','#modal [data-close-definition]']){
    const visible=await evaluate(`(()=>{const el=document.querySelector(${JSON.stringify(selector)});el.scrollIntoView({block:'center'});const r=el.getBoundingClientRect();return r.top>=0&&r.bottom<=innerHeight&&r.left>=0&&r.right<=innerWidth;})()`);
    check(visible,'button reachable '+selector+' '+width+'x'+height);
   }
   const shot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(out,`draft-${width}x${height}.png`),Buffer.from(shot.data,'base64'));
  }
  }
  const report={result:'PASS',mode:journeyMode?'journey':submitMode?'submit':accessMode?'access-errors':'draft',viewport:journeyMode?viewport:'multiple',checks:pass,artifactDirectory:out,evidence,scope:'Actual Chrome + local HTTP SQLite Consent / Fake answer Gateway; no MySQL persistence'};fs.writeFileSync(path.join(out,'result.json'),JSON.stringify(report,null,2));console.log(JSON.stringify({...report,evidence:undefined},null,2));
 }finally{if(socket)socket.close();browser.kill();}
})().catch(error=>{console.error(error);process.exitCode=1;});
