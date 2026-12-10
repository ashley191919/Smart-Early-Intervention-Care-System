(function(root,factory){const common=typeof module==='object'&&module.exports,value=factory(common?require('./medical-assessment-rounds.js'):root.MedicalAssessmentRounds);if(common)module.exports=value;else root.MedicalFormRecordsActions=value;})(typeof window==='object'?window:globalThis,function(rounds){
 'use strict';
 const messages={confirm:'已確認本輪指派。',reopen:'已重開當輪指派。',next:'已建立下一輪評估。',cancel:'已取消問卷指派。'};
 function createFlow({client,getContext,getState,reload,onChange=()=>{}}){
  let state={phase:'idle',message:'',lastConfirmed:false},scope='',epoch=0,busy=false;
  const key=()=>{const c=getContext();return c?.caseId&&c.sessionKey?JSON.stringify([c.caseId,c.sessionKey,c.role,c.permissions]):'';};
  const manager=()=>{const c=getContext();return c?.role==='CASE_MANAGER'&&c.permissions?.includes('form.assign')&&c.permissions?.includes('questionnaire.task.read');};
  function clear(){epoch++;scope='';state={phase:'idle',message:'',lastConfirmed:false};}
  function snapshot(){if(scope&&scope!==key())clear();return {...state};}
  const emit=()=>{onChange(snapshot());return snapshot();};
  function allowed(action,task){
   snapshot();const source=getState(),current=source.completionPhase==='ready'?source.completion?.currentRound:null;
   if(busy||state.phase==='check'||!manager()||!key()||!['ready','empty'].includes(source.phase))return false;
   if(action==='cancel')return source.rows.some(row=>row.taskId===task?.taskId)&&rounds.canCancel(current,task);
   return rounds.canChange(current,action);
  }
  async function refresh(){
   if(busy||!key())return snapshot();scope=key();const k=scope,e=epoch;busy=true;const prior=state.lastConfirmed?state.message:'';state={...state,phase:'checking',message:'正在重新查詢…'};emit();
   try{await reload();if(e===epoch&&k===key()){const source=getState(),ready=['ready','empty'].includes(source.phase)&&source.completionPhase==='ready';state={...state,phase:ready?'idle':'check',message:ready?'已重新查詢，請確認後再操作。':prior+'重新查詢失敗，請稍後重試。'};}}
   catch{if(e===epoch&&k===key())state={...state,phase:'check',message:prior+'重新查詢失敗，請稍後重試。'};}
   finally{busy=false;}return emit();
  }
  async function run(action,{task,reason}={}){
   if(!allowed(action,task))return snapshot();
   if(action==='cancel'&&(!reason?.trim()||reason.trim().length>500)){state={...state,message:'請填寫取消原因（最多 500 字）。'};return emit();}
   const current=getState().completion.currentRound,k=key(),e=epoch,id=getContext().caseId;scope=k;busy=true;state={phase:'saving',message:'正在處理…',lastConfirmed:false};emit();let saved=false,conflict=false,problem='';
   try{if(action==='cancel')await client.cancel(id,task,current,reason);else await client.change(id,action,current);saved=true;}
   catch(error){conflict=error.status===409;problem=error.message||'無法確認操作結果，請先重新查詢。';}
   if(e===epoch&&k===key()){
    if(saved||conflict){
     state={...state,lastConfirmed:saved,message:saved?messages[action]+'正在重新查詢。':'資料已變更，正在重新查詢。'};emit();
     try{await reload();}catch{}
     if(e===epoch&&k===key()){const source=getState(),ready=['ready','empty'].includes(source.phase)&&source.completionPhase==='ready';state={phase:ready?'idle':'check',lastConfirmed:saved,message:saved?messages[action]+(ready?'':'但重新查詢失敗，請重試查核。'):ready?'資料已變更，已重新查詢；請確認後再操作。':'資料已變更，但重新查詢失敗，請重試查核。'};}
    }else state={phase:'check',lastConfirmed:false,message:problem+'請先重新查詢確認，勿重複送出。'};
   }
   busy=false;return emit();
  }
  return Object.freeze({snapshot,allowed,run,refresh,clear});
 }
 return Object.freeze({createFlow});
});
