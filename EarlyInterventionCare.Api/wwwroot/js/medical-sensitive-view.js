// Explicit, audited disclosure. Raw values live only in the requested field until hidden.
(function(root,factory){const value=factory();if(typeof module==='object'&&module.exports)module.exports=value;else root.MedicalSensitiveView=value;})(typeof window==='object'?window:globalThis,function(){
 'use strict';
 function attach(container,{caseId,guardianId,getContext,cookieFetch}={}){
  const doc=container.ownerDocument,win=doc.defaultView,states=[];let disposed=false;
  const allowed=()=>{const c=getContext();return c?.role==='CASE_MANAGER'&&['case.read','case.update','case.sensitive.read'].every(p=>c.permissions?.includes(p));};
  const scope=()=>JSON.stringify(getContext());
  const paths={'detail-national-id':['nationalId'],'detail-address':['address'],'detail-phone':['primaryContact','phone'],'detail-email':['primaryContact','email']};
  const unknown='已隱匿（資料狀態未確認）';
  for(const [id,path]of Object.entries(paths)){
   const field=container.querySelector('#'+id),button=field?.parentElement.querySelector('button');if(!button)continue;
   const label=field.parentElement.parentElement.querySelector('dt').textContent,initial=field.textContent==='未提供'?unknown:field.textContent;
   const state={field,button,initial,epoch:0,shown:false};states.push(state);
   const hide=()=>{state.epoch++;state.shown=false;field.textContent=initial;button.setAttribute('aria-pressed','false');button.setAttribute('aria-label','查看'+label);button.disabled=!allowed();button.title=allowed()?'查閱將留下稽核紀錄':'您沒有完整資料查閱權限';};
   state.hide=hide;hide();
   const click=async()=>{
    if(disposed||!allowed())return;
    if(state.shown){hide();return;}
    const generation=++state.epoch,key=scope();button.disabled=true;field.textContent='查詢中…';
    try{
     const response=await cookieFetch('/api/cases/'+caseId+'/sensitive',{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});
     if(disposed||generation!==state.epoch||scope()!==key||!allowed())return;
     if(!response.ok)throw {status:response.status};
     if(!response.headers.get('content-type')?.includes('application/json'))throw {};
     let raw=await response.json();
     if(disposed||generation!==state.epoch||scope()!==key||!allowed()){raw=null;return;}
     if(raw?.caseId!==caseId||path[0]==='primaryContact'&&raw.primaryContact!=null&&raw.primaryContact.guardianId!==guardianId)throw {};
     const owner=path.length===1?raw:raw.primaryContact;
     if(owner!=null&&!Object.hasOwn(owner,path.at(-1)))throw {};
     const value=owner?.[path.at(-1)];
     if(value!==null&&value!==undefined&&typeof value!=='string')throw {};
     field.textContent=owner===null||value===null||value===''?'未提供':typeof value==='string'?value:unknown;
     raw=null;state.shown=true;button.setAttribute('aria-pressed','true');button.setAttribute('aria-label','隱匿'+label);button.title='再次點擊恢復隱匿';
    }catch(error){if(!disposed&&generation===state.epoch&&scope()===key){field.textContent=error.status===403?'無查閱權限':error.status===401?'請重新登入':'查詢失敗，請重試';}}
    finally{if(!disposed&&generation===state.epoch)button.disabled=!allowed();}
   };
   button.addEventListener('click',click);state.click=click;
  }
  const clear=()=>states.forEach(s=>s.hide());
  const hidden=()=>{if(doc.hidden)clear();};
  for(const name of ['staff-permissions-changed','medical-case-context-changed'])doc.addEventListener(name,clear);
  doc.addEventListener('visibilitychange',hidden);win.addEventListener('pagehide',clear);
  return {clear,dispose(){clear();disposed=true;states.forEach(s=>s.button.removeEventListener('click',s.click));for(const name of ['staff-permissions-changed','medical-case-context-changed'])doc.removeEventListener(name,clear);doc.removeEventListener('visibilitychange',hidden);win.removeEventListener('pagehide',clear);}};
 }
 return Object.freeze({attach});
});
