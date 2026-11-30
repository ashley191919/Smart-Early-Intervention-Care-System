"use strict";
(function(root){
 let serverDialog=null,serverReject=null,generation=0;
 function invalidate(){
  generation++;
  if(serverDialog){serverDialog.close();serverDialog.remove();serverDialog=null;}
  if(serverReject){const reject=serverReject;serverReject=null;reject(Object.assign(new Error("同意流程已取消"),{code:"CONSENT_CANCELLED"}));}
 }
 root.addEventListener("pagehide",invalidate);
 async function ensure(api) {
  invalidate();const run=generation;
  const client=root.EarlyCareParentConsentClient.create(api,()=>crypto.randomUUID());
  const context=await client.load();
  if(run!==generation)throw Object.assign(new Error('同意流程已取消。'),{code:'CONSENT_CANCELLED'});
  for(let index=0;index<context.targets.length;index++){
   const target=context.targets[index];
   if(target.dataUseDecision==='AGREED'&&target.consentId)continue;
   if(target.dataUseDecision==='DECLINED')throw Object.assign(new Error('目前沒有有效的資料使用同意，請聯絡醫療團隊。'),{status:403,code:'CONSENT_REQUIRED'});
   await new Promise((resolve,reject)=>{
    const modal=document.createElement('dialog');modal.className='parent-entry-consent';modal.setAttribute('aria-labelledby','server-consent-title');
    modal.innerHTML='<form><div class="entry-heading"><span class="entry-eyebrow">開始填寫前</span><h2 id="server-consent-title" tabindex="-1"></h2><p class="entry-version"></p></div><section class="entry-copy"><p class="entry-document"></p></section><label class="entry-check"><input name="dataUse" type="checkbox" required><span>我已閱讀並同意以上資料使用說明。<small>必選</small></span></label><fieldset class="entry-teacher"><legend>是否同意教師參與填答？</legend><label><input type="radio" name="teacher" value="UNDECIDED" checked>尚未決定</label><label><input type="radio" name="teacher" value="AGREED">同意</label><label><input type="radio" name="teacher" value="DECLINED">不同意</label><p>不同意或尚未決定，不影響家長自己的問卷填答。</p></fieldset><p class="entry-error" role="alert" hidden></p><div class="entry-actions"><button class="entry-primary" type="submit" disabled>確認並進入</button><button class="entry-secondary" type="button" data-exit>返回登入</button></div></form>';
    modal.querySelector('h2').textContent=context.document.title;
    modal.querySelector('.entry-version').textContent='版本 '+context.document.version+(context.targets.length>1?` · 第 ${index+1}／${context.targets.length} 個同意範圍`:'');
    modal.querySelector('.entry-document').textContent=context.document.content;
    serverDialog=modal;serverReject=reject;
    const finish=()=>{modal.close();modal.remove();serverDialog=null;serverReject=null;};
    const form=modal.querySelector('form'),confirm=form.querySelector('[type=submit]'),error=modal.querySelector('.entry-error');let sending=false,needsReload=false;
    const reload=document.createElement('button');reload.type='button';reload.className='entry-secondary';reload.textContent='重新載入同意書';reload.hidden=true;
    confirm.after(reload);
    reload.addEventListener('click',()=>{if(!sending)root.location.reload();});
    form.elements.dataUse.addEventListener('change',()=>{confirm.disabled=!form.elements.dataUse.checked||sending||needsReload;});
    const exit=()=>{if(sending)return;root.EarlyCareParentSession.signOut();finish();reject(Object.assign(new Error('請先完成同意流程。'),{code:'CONSENT_CANCELLED'}));root.location.assign('/parent-mvp-login.html');};
    modal.querySelector('[data-exit]').addEventListener('click',exit);modal.addEventListener('cancel',event=>{event.preventDefault();exit();});
    form.addEventListener('submit',async event=>{
     event.preventDefault();if(sending||needsReload||!form.elements.dataUse.checked)return;sending=true;confirm.disabled=true;error.hidden=true;
     const inputs=[...form.querySelectorAll('input')];inputs.forEach(input=>input.disabled=true);
     try{await client.save(context.document,target,'AGREED',form.elements.teacher.value);if(run!==generation)return;finish();resolve();}
     catch(e){if(run!==generation)return;if(e.status===401){finish();reject(e);return;}if(e.code==='CONSENT_VERSION_CHANGED'){needsReload=true;confirm.hidden=true;reload.hidden=false;}error.textContent=e.message;error.hidden=false;error.tabIndex=-1;error.focus();}
     finally{sending=false;confirm.disabled=needsReload||!form.elements.dataUse.checked;inputs.forEach(input=>input.disabled=needsReload);}
    });
    document.body.append(modal);modal.showModal();modal.querySelector('h2').focus();
   });
  }
 }
 root.EarlyCareParentEntryConsent = Object.freeze({ensure,invalidate});
 // Direct links to the browser questionnaire get the same entry UI. No API is
 // called and no grant is created by either checkbox.
})(window);
