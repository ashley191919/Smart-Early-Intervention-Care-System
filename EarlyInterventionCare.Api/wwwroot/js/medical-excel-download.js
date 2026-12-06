(function(root,factory){const c=typeof module==='object'&&module.exports;const value=factory(c?require('./medical-case-operation-core.js'):root.MedicalCaseOperationCore);if(c)module.exports=value;else root.MedicalExcelDownload=value;})(typeof window==='object'?window:globalThis,function(core){
 'use strict';
 const contentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheet';
 class DownloadError extends Error{constructor(status){super(({401:'登入已逾時，請重新登入。',403:'您沒有匯出此份表單的權限。',404:'找不到可匯出的表單。',409:'這份表單尚未提交。',422:'表單格式或內容無法匯出，未產生檔案。',503:'匯出服務暫時無法使用。'})[status]||'下載失敗，請重新查詢後再試。');this.status=status;}}
 function createClient({enabled=false,cookieFetch}={}){return {async download(caseId,taskId){
  if(!enabled||typeof cookieFetch!=='function')throw new DownloadError(403);
  if(!core.uuid(caseId)||!core.uuid(taskId))throw new DownloadError(400);
  let r;try{r=await cookieFetch(`/api/cases/${caseId}/tasks/${taskId}/export.xlsx`,{method:'GET',headers:{Accept:contentType},cache:'no-store',redirect:'error'});}catch{throw new DownloadError(0);}
  if(r.status!==200)throw new DownloadError(r.status);
  const disposition=r.headers.get('content-disposition')||'',match=/(?:^|;)\s*filename="?([A-Za-z0-9_-][A-Za-z0-9_.-]{0,234}\.xlsx)"?(?:;|$)/i.exec(disposition);
  if(r.headers.get('content-type')?.split(';')[0].trim().toLowerCase()!==contentType||!/^attachment\s*;/i.test(disposition)||!match||match[1].includes('..'))throw new DownloadError(0);
  try{const bytes=new Uint8Array(await r.arrayBuffer());if(bytes.length<4||bytes.length>50*1024*1024||bytes[0]!==80||bytes[1]!==75||bytes[2]!==3||bytes[3]!==4)throw Error();return {fileName:match[1],bytes};}catch{throw new DownloadError(0);}
 }};}
 function attach(doc,{client,getContext,enabled=false,save}={}){
  if(!enabled)return {dispose(){}};
  const button=doc.querySelector('.response-export button'),note=doc.getElementById('response-export-note');let busy=false,epoch=0,disposed=false;
  const context=()=>{const c=getContext();return c&&core.uuid(c.caseId)&&core.uuid(c.taskId)&&c.taskStatus==='SUBMITTED'&&c.exportAllowed===true&&typeof c.sessionKey==='string'&&c.sessionKey?JSON.stringify([c.caseId,c.taskId,c.sessionKey]):'';};
  function refresh(){button.disabled=busy||!context();}
  async function click(){if(disposed||busy||!context())return;const k=context(),e=epoch,c=getContext();busy=true;refresh();note.textContent='正在下載…';let url;
   try{const file=await client.download(c.caseId,c.taskId);if(disposed||e!==epoch||context()!==k)return;
    if(save)await save(file);else{url=doc.defaultView.URL.createObjectURL(new Blob([file.bytes],{type:contentType}));const a=doc.createElement('a');a.href=url;a.download=file.fileName;doc.body.append(a);a.click();a.remove();}
    if(e===epoch&&context()===k)note.textContent='已交由瀏覽器下載，請確認下載檔案。';
   }catch(error){if(e===epoch&&context()===k)note.textContent=error instanceof DownloadError?error.message:new DownloadError(0).message;}
   finally{if(url)doc.defaultView.setTimeout(()=>doc.defaultView.URL.revokeObjectURL(url),1000);busy=false;if(!disposed)refresh();}
  }
  const clear=()=>{epoch++;note.textContent='目前無可下載檔案';refresh();};const off=core.lifecycle(doc,clear);button.addEventListener('click',click);refresh();
  return {refresh,dispose(){disposed=true;epoch++;off();button.removeEventListener('click',click);button.disabled=true;note.textContent='目前無可下載檔案';}};
 }
 return Object.freeze({contentType,DownloadError,createClient,attach});
});
