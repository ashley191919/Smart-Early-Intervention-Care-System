"use strict";
(function(root){
 const guid=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
 const validId=value=>typeof value==='string'&&guid.test(value)&&value!=='00000000-0000-0000-0000-000000000000';
 const revision=value=>typeof value==='string'&&/^(0|[1-9][0-9]*)$/.test(value)&&BigInt(value)<=18446744073709551615n;
 const relationship=value=>['FATHER','MOTHER','GRANDPARENT','RELATIVE','GUARDIAN','CAREGIVER','OTHER'].includes(value);
 const accessInvalidation=e=>([401,403].includes(e?.status)||(e?.status===404&&e?.code!=='RESPONSE_NOT_FOUND'))||['ACCESS_PRECHECK_CHANGED','CONSENT_VERSION_CHANGED'].includes(e?.code);
 const unsupportedMessage='目前無法確認先前提交結果，請聯絡服務人員。';
 function create(api,uuid){
  const states=new Map();
  function state(id){if(!validId(id))throw new Error('問卷任務識別有誤。');if(!states.has(id))states.set(id,{revision:null,version:null,busy:false,conflict:false,pending:null,unsupported:false});return states.get(id);}
  const nullableText=value=>value===null||typeof value==='string';
  const timestamp=value=>typeof value==='string'&&/(Z|[+-][0-9]{2}:[0-9]{2})$/.test(value)&&Number.isFinite(Date.parse(value));
  function validAnswers(answers){return Array.isArray(answers)&&answers.every(a=>a&&typeof a.questionId==='string'&&a.questionId.trim()&&typeof a.optionValue==='string')&&new Set(answers.map(a=>a.questionId)).size===answers.length;}
  function validDraft(value,taskId){return value?.taskId===taskId&&validId(value.questionnaireVersionId)&&revision(value.revision)&&validAnswers(value.answers)&&
    nullableText(value.respondentName)&&nullableText(value.filledOn)&&nullableText(value.observation)&&
    (value.updatedAtUtc===null||timestamp(value.updatedAtUtc))&&
    (value.respondentRelationship===null||relationship(value.respondentRelationship))&&['PENDING','IN_PROGRESS'].includes(value.taskStatus);}
  const normalizedText=value=>(value??'').trim();
  const answerKey=answers=>JSON.stringify([...answers].sort((a,b)=>a.questionId.localeCompare(b.questionId)).map(a=>[a.questionId,a.optionValue]));
  function validDate(value){if(typeof value!=='string'||!/^\d{4}-\d{2}-\d{2}$/.test(value))return false;const date=new Date(value+'T00:00:00Z');return Number.isFinite(date.getTime())&&date.toISOString().slice(0,10)===value;}
  function validReceipt(value,taskId,expectedVersion){
   if(value?.taskId!==taskId||!validId(value.responseId)||!validId(value.questionnaireVersionId)||
      (expectedVersion&&value.questionnaireVersionId!==expectedVersion)||value.taskStatus!=='SUBMITTED'||typeof value.replayed!=='boolean'||
      typeof value.submittedAtUtc!=='string'||!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?Z$/.test(value.submittedAtUtc))return false;
   const date=new Date(value.submittedAtUtc);return Number.isFinite(date.getTime())&&date.toISOString().slice(0,19)===value.submittedAtUtc.slice(0,19);
  }
  async function draft(taskId){
   const s=state(taskId);if(s.busy)throw new Error('請等待目前操作完成。');s.busy=true;
   try{const value=await api(`/api/parent/tasks/${taskId}/draft`);
    if(!validDraft(value,taskId))throw new Error('無法確認草稿版本，請重新載入。');
    s.revision=value.revision;s.version=value.questionnaireVersionId;s.conflict=false;return value;
   }catch(e){s.revision=null;s.version=null;if(accessInvalidation(e)){s.pending=null;s.conflict=false;}throw e;}finally{s.busy=false;}
  }
  async function write(taskId,input,submit){
   const s=state(taskId);
   if(s.busy)throw new Error('正在儲存，請勿重複送出。');
   if(s.unsupported)throw Object.assign(new Error(unsupportedMessage),{status:409,code:'IDEMPOTENCY_VERSION_UNSUPPORTED'});
   if(s.conflict||(s.revision===null&&!(submit&&s.pending)))throw new Error('請先重新載入草稿再儲存。');
   if(!submit&&s.pending)throw new Error('上次提交結果尚未確認，請先查詢回執或重試原提交。');
   const payload={...input,expectedRevision:s.revision};
   if(!validId(payload.questionnaireVersionId)||payload.questionnaireVersionId!==(s.pending?.version??s.version))throw new Error('問卷版本與已載入的草稿不符，請重新載入。');
   if(!validAnswers(payload.answers)||![payload.respondentName,payload.filledOn,payload.observation].every(nullableText))throw new Error('草稿內容格式有誤，請確認後再儲存。');
   payload.answers=payload.answers.map(a=>({questionId:a.questionId,optionValue:a.optionValue}));
   if(submit?!relationship(payload.respondentRelationship):!(payload.respondentRelationship===null||relationship(payload.respondentRelationship)))throw new Error('請選擇與孩子的關係。');
   if(submit){
    if(!normalizedText(payload.respondentName)||normalizedText(payload.respondentName).length>50||!validDate(payload.filledOn)||normalizedText(payload.observation).length>1000)throw new Error('請確認填表人姓名、日期及補充觀察內容。');
    const fingerprint=JSON.stringify({...payload,expectedRevision:undefined});
    if(s.pending&&s.pending.fingerprint!==fingerprint)throw new Error('上次提交結果尚未確認，請保留原內容並重試，或重新查詢回執。');
    if(!s.pending){const key=uuid();if(!validId(key))throw new Error('無法建立本次提交識別，請重新確認。');s.pending={fingerprint,key,body:JSON.stringify(payload),version:payload.questionnaireVersionId};}
   }
   s.busy=true;
   try{
    const result=await api(`/api/parent/tasks/${taskId}/${submit?'submit':'draft'}`,{
     method:submit?'POST':'PUT',headers:submit?{'Idempotency-Key':s.pending.key}:{},body:submit?s.pending.body:JSON.stringify(payload)});
    if(result?.taskId!==taskId||result.questionnaireVersionId!==payload.questionnaireVersionId)throw new Error('伺服器回應與目前問卷不符，請確認保存結果。');
    if(submit){if(!validReceipt(result,taskId,payload.questionnaireVersionId))throw new Error('無法確認提交回執，請重試原提交或查詢回執。');s.pending=null;s.revision=null;}
    else{if(!validDraft(result,taskId)||!timestamp(result.updatedAtUtc)||BigInt(result.revision)<=BigInt(s.revision)||result.taskStatus!=='IN_PROGRESS'||
      result.respondentRelationship!==payload.respondentRelationship||answerKey(result.answers)!==answerKey(payload.answers)||
      normalizedText(result.respondentName)!==normalizedText(payload.respondentName)||normalizedText(result.filledOn)!==normalizedText(payload.filledOn)||
      normalizedText(result.observation)!==normalizedText(payload.observation))throw new Error('無法確認草稿保存結果，請重新載入。');s.revision=result.revision;}
    return result;
   }catch(e){if(!submit&&!accessInvalidation(e)&&(e.status===409||!e.status||e.status>=500)){
     s.conflict=true;e.draftReloadRequired=true;
     e.message=e.status===409?'草稿已更新，畫面上的輸入暫時保留。請重新載入草稿，確認伺服器內容後再繼續。':'目前無法確認草稿是否已儲存，畫面上的輸入暫時保留。請重新載入草稿確認後再繼續。';
    }if(submit&&s.pending&&!accessInvalidation(e)&&e.status!==400&&e.status!==409){
     e.submitOutcomeUnknown=true;e.message='尚未確認是否提交成功，請先查詢提交結果；若重試，會沿用原提交內容。';
    }if(e.code==='IDEMPOTENCY_VERSION_UNSUPPORTED'){s.unsupported=true;s.conflict=true;e.message=unsupportedMessage;}if(e.code==='ACCESS_PRECHECK_CHANGED')e.message='存取資格已變更，請重新確認後再填寫。';if(accessInvalidation(e)){s.revision=null;s.pending=null;s.conflict=false;}else{if(e.status===409)s.conflict=true;if(submit&&(e.status===400||e.code==='DRAFT_CONFLICT'))s.pending=null;}throw e;}finally{s.busy=false;}
  }
  async function receipt(taskId,expectedVersion){
   const s=state(taskId);if(s.busy)throw new Error('請等待目前操作完成。');s.busy=true;
   try{const r=await api(`/api/parent/tasks/${taskId}/receipt`);
    if(!validReceipt(r,taskId,expectedVersion??s.pending?.version??s.version))throw new Error('無法確認提交回執。');
    s.pending=null;s.revision=null;return r;
   }catch(e){if(accessInvalidation(e)){s.pending=null;s.revision=null;s.version=null;}
    if(e.code==='RESPONSE_NOT_FOUND')e.message='尚未查到提交回執，請保留原內容，稍後查詢或重試原提交。';throw e;
   }finally{s.busy=false;}
  }
  return Object.freeze({draft,save:(id,input)=>write(id,input,false),submit:(id,input)=>write(id,input,true),receipt});
 }
 root.EarlyCareParentQuestionnaireClient=Object.freeze({create,isAccessInvalidation:accessInvalidation});
})(typeof window==='undefined'?globalThis:window);
