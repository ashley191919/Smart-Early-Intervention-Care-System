"use strict";
(function(root){
 const guid=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
 const decisions=["UNDECIDED","AGREED","DECLINED"];
 function validId(value) { return typeof value === 'string' && guid.test(value) && value !== '00000000-0000-0000-0000-000000000000'; }
 function validDocument(document) {
  return document && validId(document.documentVersionId) && ['ACCOUNT','CASE'].includes(document.scopeCode) &&
   typeof document.title === 'string' && document.title.trim().length > 0 && document.title.length <= 200 &&
   typeof document.version === 'string' && document.version.trim().length > 0 && document.version.length <= 32 &&
   typeof document.content === 'string' && document.content.trim().length > 0 && document.content.length <= 50000 &&
   typeof document.contentHash === 'string' && /^[0-9a-f]{64}$/i.test(document.contentHash);
 }
 function validTarget(target, scope) {
  return target && decisions.includes(target.dataUseDecision) && decisions.includes(target.teacherParticipation) &&
   (scope === 'CASE' ? validId(target.caseId) : target.caseId === null) &&
   (target.consentId === null || validId(target.consentId)) &&
   (target.dataUseDecision === 'UNDECIDED' || validId(target.consentId));
 }
 function create(api,uuid){
  let pending=null, saving=false, requiresReload=false;
  async function load(){
   const result=await api('/api/parent/consent/context');
   if(!validDocument(result?.document)||!Array.isArray(result.targets)||!result.targets.length||
      result.targets.some(t=>!validTarget(t,result.document.scopeCode))||
      new Set(result.targets.map(t=>t.caseId)).size!==result.targets.length)
    throw new Error('無法取得適用的同意文件，請聯絡醫療團隊。');
   requiresReload=false;
   return result;
  }
  async function save(document,target,dataUseDecision,teacherParticipation){
   if(requiresReload)throw Object.assign(new Error('同意文件已更新，請重新載入並閱讀。'),{code:'CONSENT_VERSION_CHANGED'});
   if(saving)throw Object.assign(new Error('正在儲存同意選項，請稍候。'),{code:'CONSENT_REQUEST_IN_PROGRESS'});
   if(!validDocument(document)||!validTarget(target,document.scopeCode)||
      !['AGREED','DECLINED'].includes(dataUseDecision)||!decisions.includes(teacherParticipation))throw new Error('請確認同意文件與選項。');
   const input={documentVersionId:document.documentVersionId,contentHash:document.contentHash,caseId:target.caseId,dataUseDecision,teacherParticipation};
   const fingerprint=JSON.stringify(input);
   if(pending&&pending.fingerprint!==fingerprint)throw Object.assign(new Error('上次送出結果尚未確認，請重新載入同意狀態後再變更選項。'),{code:'CONSENT_OUTCOME_UNKNOWN'});
   if(!pending){
    const requestId=uuid();
    if(!validId(requestId))throw new Error('無法建立同意請求，請重新載入。');
    pending={fingerprint,requestId};
   }
   saving=true;
   try {
    const receipt=await api('/api/parent/consent',{method:'POST',body:JSON.stringify({...input,requestId:pending.requestId})});
    if(!receipt||!validId(receipt.consentId)||receipt.documentVersionId!==input.documentVersionId||receipt.caseId!==input.caseId||
       receipt.dataUseDecision!==input.dataUseDecision||receipt.teacherParticipation!==input.teacherParticipation||
       typeof receipt.replayed!=='boolean'||typeof receipt.recordedAtUtc!=='string'||
       !receipt.recordedAtUtc.endsWith('Z')||!Number.isFinite(Date.parse(receipt.recordedAtUtc)))
     throw new Error('無法確認同意保存結果，請重新載入。');
    pending=null;return receipt;
   } catch(error) {
    if(error.code==='CONSENT_VERSION_CHANGED'){pending=null;requiresReload=true;}
    throw error;
   } finally {saving=false;}
  }
  return Object.freeze({load,save});
 }
 root.EarlyCareParentConsentClient=Object.freeze({create});
})(typeof window==='undefined'?globalThis:window);
