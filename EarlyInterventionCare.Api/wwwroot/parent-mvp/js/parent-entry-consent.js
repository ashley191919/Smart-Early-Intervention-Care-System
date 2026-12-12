"use strict";
(function(root){
 let serverDialog=null,serverReject=null,generation=0;
 function invalidate(){
  generation++;
  if(serverDialog){serverDialog.close();serverDialog.remove();serverDialog=null;}
  if(serverReject){const reject=serverReject;serverReject=null;reject(Object.assign(new Error("同意流程已取消"),{code:"CONSENT_CANCELLED"}));}
 }
 root.addEventListener("pagehide",invalidate);
 async function ensure(api, options = {}) {
  invalidate();const run=generation;
  const client=root.EarlyCareParentConsentClient.create(api,()=>crypto.randomUUID());
  const context=await client.load();
  if(run!==generation)throw Object.assign(new Error('同意流程已取消。'),{code:'CONSENT_CANCELLED'});
  for(let index=0;index<context.targets.length;index++){
   const target=context.targets[index];
   const recorded=target.dataUseDecision==='AGREED'&&!!target.consentId;
   if(recorded&&!options.review)continue;
   if(target.dataUseDecision==='DECLINED')throw Object.assign(new Error('目前沒有有效的資料使用同意，請聯絡醫療團隊。'),{status:403,code:'CONSENT_REQUIRED'});
   await new Promise((resolve,reject)=>{
    const modal=document.createElement('dialog');modal.className='parent-entry-consent';modal.setAttribute('aria-labelledby','server-consent-title');
    modal.innerHTML=`<form>
     <div class="entry-heading">
      <span class="entry-eyebrow">開始填寫前</span>
      <h2 id="server-consent-title" tabindex="-1">資料使用與教師填答同意</h2>
      <p>請閱讀以下說明，並選擇是否同意邀請教師協助填寫。</p>
     </div>
     <section class="entry-copy" aria-labelledby="entry-data-title">
      <h3 id="entry-data-title">問卷資料使用</h3>
      <p class="entry-version"></p>
      <p class="entry-document"></p>
      <label class="entry-check"><input name="dataUse" type="checkbox" required><span>我已閱讀並同意以上資料使用說明。<small>必選</small></span></label>
     </section>
     <section class="entry-copy" aria-labelledby="entry-teacher-title">
      <h3 id="entry-teacher-title">邀請教師協助填寫</h3>
      <p>您可以選擇同意邀請教師提供孩子在校園的觀察。教師僅填寫指定問卷，家長端不顯示教師答案。</p>
      <label class="entry-check"><input name="teacher" type="checkbox"><span>我同意邀請教師填寫本次指定問卷。<small>選填，不影響家長填寫問卷</small></span></label>
     </section>
     <p class="entry-error" role="alert" hidden></p>
     <div class="entry-actions"><button class="entry-primary" type="submit" disabled>確認並進入</button><button class="entry-secondary" type="button" data-exit>返回登入</button></div>
    </form>`;
    modal.querySelector('#server-consent-title').textContent=context.document.title;
    modal.querySelector('.entry-version').textContent='版本 '+context.document.version+(context.targets.length>1?` · 第 ${index+1}／${context.targets.length} 個同意範圍`:'');
    modal.querySelector('.entry-document').textContent=context.document.content;
    serverDialog=modal;serverReject=reject;
    const finish=()=>{modal.close();modal.remove();serverDialog=null;serverReject=null;};
    const form=modal.querySelector('form'),confirm=form.querySelector('[type=submit]'),error=modal.querySelector('.entry-error');let sending=false,needsReload=false;
    const reload=document.createElement('button');reload.type='button';reload.className='entry-secondary';reload.textContent='重新載入同意書';reload.hidden=true;
    confirm.after(reload);
    reload.addEventListener('click',()=>{if(!sending)root.location.reload();});
    form.elements.dataUse.addEventListener('change',()=>{confirm.disabled=!form.elements.dataUse.checked||sending||needsReload;});
    if(recorded){
     modal.querySelector('.entry-eyebrow').textContent='已保存的同意紀錄';
     modal.querySelector('.entry-heading p').textContent='可查看資料使用同意，並調整教師參與選項。';
     form.elements.dataUse.checked=true;form.elements.dataUse.disabled=true;
     form.elements.teacher.checked=target.teacherParticipation==='AGREED';
     confirm.textContent='儲存教師參與選項';confirm.disabled=true;
     form.elements.teacher.addEventListener('change',()=>{confirm.disabled=sending||(form.elements.teacher.checked===(target.teacherParticipation==='AGREED'));});
     reload.textContent='重新載入同意書';
     form.addEventListener('submit',async event=>{
      event.preventDefault();if(sending||confirm.disabled)return;sending=true;confirm.disabled=true;form.elements.teacher.disabled=true;error.hidden=true;
      try{
       const caseId=target.caseId||options.caseId;
       if(!caseId)throw new Error('請先選擇孩子。');
       await api('/api/parent/cases/'+encodeURIComponent(caseId)+'/teacher-participation',{method:'POST',body:JSON.stringify({consentId:target.consentId,expectedParticipation:target.teacherParticipation,teacherParticipation:form.elements.teacher.checked?'AGREED':'DECLINED'})});
       finish();resolve();
      }catch(e){error.textContent=e.message;error.hidden=false;}
      finally{sending=false;form.elements.teacher.disabled=false;confirm.disabled=form.elements.teacher.checked===(target.teacherParticipation==='AGREED');}
     });
     const close=modal.querySelector('[data-exit]');close.textContent='關閉';
     close.addEventListener('click',()=>{if(!sending){finish();resolve();}});
     modal.addEventListener('cancel',event=>{event.preventDefault();if(!sending){finish();resolve();}});
     document.body.append(modal);modal.showModal();modal.querySelector('h2').focus();
     return;
    }
    const exit=()=>{if(sending)return;root.EarlyCareParentSession.signOut();finish();reject(Object.assign(new Error('請先完成同意流程。'),{code:'CONSENT_CANCELLED'}));root.location.assign('/?role=parent');};
    modal.querySelector('[data-exit]').addEventListener('click',exit);modal.addEventListener('cancel',event=>{event.preventDefault();exit();});
    form.addEventListener('submit',async event=>{
     event.preventDefault();if(sending||needsReload||!form.elements.dataUse.checked)return;sending=true;confirm.disabled=true;error.hidden=true;
     const inputs=[...form.querySelectorAll('input')];inputs.forEach(input=>input.disabled=true);
     try{await client.save(context.document,target,'AGREED',form.elements.teacher.checked?'AGREED':'UNDECIDED');if(run!==generation)return;finish();resolve();}
     catch(e){if(run!==generation)return;if(e.status===401){finish();reject(e);return;}if(e.code==='CONSENT_VERSION_CHANGED'){needsReload=true;confirm.hidden=true;reload.hidden=false;}error.textContent=e.message;error.hidden=false;error.tabIndex=-1;error.focus();}
     finally{sending=false;confirm.disabled=needsReload||!form.elements.dataUse.checked;inputs.forEach(input=>input.disabled=needsReload);}
    });
    document.body.append(modal);modal.showModal();modal.querySelector('h2').focus();
   });
  }
 }
 root.EarlyCareParentEntryConsent = Object.freeze({ensure,invalidate});
})(window);
