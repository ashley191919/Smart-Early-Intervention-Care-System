(function(root,factory){const c=typeof module==='object'&&module.exports,value=factory(c?require('./medical-api.js'):root.MedicalApi);if(c)module.exports=value;else root.MedicalAssessmentRounds=value;})(typeof window==='object'?window:globalThis,function(api){
 'use strict';
 const locked=r=>!r||r.assignmentRound===null||['FORM_COMPLETED','COMPLETED'].includes(r.caseStatus);
 const canChange=(r,action)=>!locked(r)&&(action==='next'?r.assignmentRound<2147483647:action==='confirm'?r.assignmentsConfirmedAtUtc===null:action==='reopen'?r.assignmentsConfirmedAtUtc!==null:false);
 const canAssign=r=>!locked(r)&&r.assignmentsConfirmedAtUtc===null;
 const canCancel=(r,t)=>!!t&&canAssign(r)&&t.assignmentRound===r.assignmentRound&&['PENDING','IN_PROGRESS'].includes(t.taskStatus);
 // Only a server recommendation can select a version; never infer publication order here.
 function selectAssignableVersion(versions){
  const published=versions.filter(v=>v?.versionStatus==='PUBLISHED');
  const id=published[0]?.recommendedQuestionnaireVersionId;
  if(!api.uuid(id)||published.some(v=>v.recommendedQuestionnaireVersionId!==id))return null;
  const candidates=published.filter(v=>v.questionnaireVersionId===id);
  if(candidates.length!==1)return null;
  const v=candidates[0];
  return api.uuid(v.questionnaireId)&&['PARENT','TEACHER'].includes(v.respondentRole)&&published.every(x=>x.questionnaireId===v.questionnaireId&&x.respondentRole===v.respondentRole)?v:null;
 }
 function createClient({cookieFetch,apiClient}={}){
  async function post(caseId,suffix,body){
   if(!api.uuid(caseId)||typeof cookieFetch!=='function')throw new api.MedicalApiError(400,'INVALID_INPUT');
   let response;try{response=await cookieFetch(`/api/cases/${caseId}/${suffix}`,{method:'POST',cache:'no-store',redirect:'error',headers:{Accept:'application/json','Content-Type':'application/json'},body:JSON.stringify(body)});}catch{throw new api.MedicalApiError(0,'NETWORK_ERROR');}
   const value=await api.readJson(response);if(response.status!==200||!response.headers.get('content-type')?.includes('application/json'))throw new api.MedicalApiError(0,'INVALID_RESPONSE');return value;
  }
  return {
   async read(caseId,manage=false){
    const [detail,tasks,completion,versions]=await Promise.all([apiClient.caseDetail(caseId),apiClient.tasks(caseId),apiClient.taskCompletion(caseId),manage?apiClient.questionnaireVersions(caseId):[]]);
    if(!Object.hasOwn(completion,'currentRound'))throw new api.MedicalApiError(0,'INVALID_RESPONSE');
    return {detail,tasks,completion,versions};
   },
   async change(caseId,action,current){if(!canChange(current,action))throw new api.MedicalApiError(409,'ROUND_STATE_CONFLICT');return api.currentRoundDto(await post(caseId,'assessment-round/'+action,{expectedRevision:current.revision}));},
   async cancel(caseId,task,current,reason){
    if(!api.uuid(task?.taskId)||task.caseId!==caseId||!canCancel(current,task))throw new api.MedicalApiError(409,'TASK_NOT_CANCELLABLE');
    reason=typeof reason==='string'?reason.trim():'';if(!reason||reason.length>500)throw new api.MedicalApiError(400,'INVALID_INPUT');
    const value=await post(caseId,'tasks/'+task.taskId+'/cancel',{reason});
    if(value?.caseId!==caseId||value.taskId!==task.taskId||value.taskStatus!=='CANCELLED'||!api.uuid(value.cancelledByUserId)||typeof value.cancelledAtUtc!=='string'||!Number.isFinite(Date.parse(value.cancelledAtUtc))||value.cancellationReason!==reason)throw new api.MedicalApiError(0,'INVALID_RESPONSE');
    api.taskDto({...task,taskStatus:'CANCELLED',submittedAtUtc:null,cancelledAtUtc:value.cancelledAtUtc,cancelledByUserId:value.cancelledByUserId,cancellationReason:value.cancellationReason},caseId);
    return {caseId,taskId:task.taskId,taskStatus:'CANCELLED',cancelledAtUtc:value.cancelledAtUtc,cancelledByUserId:value.cancelledByUserId,cancellationReason:value.cancellationReason,currentRound:api.currentRoundDto(value.currentRound)};
   },
   assignBatch:(id,versions,current)=>{if(!canAssign(current))throw new api.MedicalApiError(409,'ROUND_ASSIGNMENT_CLOSED');return apiClient.assignBatch(id,versions.map(v=>({questionnaireVersionId:v.questionnaireVersionId,respondentRole:v.respondentRole,assignmentRound:current.assignmentRound,isRequired:true})));},
   assign:(id,version,current,required)=>{if(!canAssign(current))throw new api.MedicalApiError(409,'ROUND_ASSIGNMENT_CLOSED');return apiClient.assignTask(id,{questionnaireVersionId:version.questionnaireVersionId,respondentRole:version.respondentRole,assignmentRound:current.assignmentRound,isRequired:required});},
   async history(caseId){const response=await cookieFetch(`/api/cases/${caseId}/status-history?page=1&pageSize=10`,{method:'GET',cache:'no-store',redirect:'error',headers:{Accept:'application/json'}});const v=await api.readJson(response);if(v?.caseId!==caseId||!Array.isArray(v.items))throw new api.MedicalApiError(0,'INVALID_RESPONSE');return v;}
  };
 }
 function createFlow({client,getContext,onChange=()=>{},includeHistory=true}){
  let state={phase:'idle',data:null,message:''},epoch=0,scope='',busy=false;
  const key=()=>{const c=getContext();return c&&api.uuid(c.caseId)&&c.sessionKey&&c.permissions?.includes('questionnaire.task.read')?JSON.stringify([c.caseId,c.sessionKey,c.role,[...c.permissions].sort()]):'';};
  const manager=()=>getContext()?.role==='CASE_MANAGER'&&getContext()?.permissions?.includes('form.assign');
  const snapshot=()=>{if(scope&&scope!==key())clear();return structuredClone(state);};
  const emit=()=>{onChange(snapshot());return snapshot();};
  function clear(){epoch++;scope='';state={phase:'idle',data:null,message:''};}
  async function load(internal=false){if(busy&&!internal)return snapshot();const k=key();scope=k;const e=++epoch;state={...state,phase:'loading',data:null};emit();
   if(!k){state={phase:'error',data:null,message:'您沒有查閱問卷任務的權限。'};return emit();}
   try{const c=getContext(),data=await client.read(c.caseId,manager());
    if(e===epoch&&k===key()){
     if(includeHistory&&c.permissions.includes('case.status_history.read'))data.history=await client.history(c.caseId);
     if(e===epoch&&k===key())state={phase:'ready',data,message:''};
    }
   }catch(error){if(e===epoch&&k===key())state={phase:'error',data:null,status:error.status||0,message:error.message||'無法讀取資料。'};}
   return emit();
  }
  async function mutate(action,input){snapshot();if(busy||state.phase!=='ready'||!manager()||!key())return {...snapshot(),lastConfirmed:false};
   const data=state.data,current=data.completion.currentRound;
   if(action==='assign'?!canAssign(current):action==='cancel'?!canCancel(current,input?.task):!canChange(current,action))return {...snapshot(),lastConfirmed:false};
   busy=true;const k=key(),e=epoch;state={...state,phase:'saving',message:'正在處理…',lastConfirmed:false};emit();let saved=false,conflict=false,problem='';
   try{
    if(action==='assign'){if(input.versions)await client.assignBatch(getContext().caseId,input.versions,current);else await client.assign(getContext().caseId,input.version,current,input.required);}
    else if(action==='cancel')await client.cancel(getContext().caseId,input.task,current,input.reason);
    else await client.change(getContext().caseId,action,current);
    saved=true;
   }catch(error){conflict=error.status===409;problem=error.message||'無法確認操作結果，請先重新查詢。';}
   if(e===epoch&&k===key()){
    if(saved||conflict){await load(true);if(k===key())state={...state,message:saved?(state.phase==='ready'?'操作已完成，已重新查詢正式資料。':'操作已完成，但重新查詢失敗。'):'資料已變更，已重新查詢；請確認後再操作。',lastConfirmed:saved};}
    else state={...state,phase:'error',message:problem,data:null};
   }
   busy=false;return emit();
  }
  return {load,mutate,snapshot,clear,canManage:manager};
 }
 return Object.freeze({canChange,canAssign,canCancel,selectAssignableVersion,createClient,createFlow});
});
