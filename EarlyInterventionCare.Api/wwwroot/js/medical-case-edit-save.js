(function(root,factory){
 const common=typeof module==='object'&&module.exports;
 const value=factory(common?require('./medical-case-edit-api.js'):root.MedicalCaseEditCandidate,
  common?require('./medical-case-status.js'):root.MedicalCaseStatus);
 if(common)module.exports=value;else root.MedicalCaseEditSave=value;
})(typeof window==='object'?window:globalThis,function(edit,status){
 'use strict';
 const fields=['childName','birthDate','sex','address'];
 const basic=dto=>Object.fromEntries(fields.map(key=>[key,dto[key]??null]));
 const equal=(a,b)=>fields.every(key=>a[key]===b[key]);
 const values=dto=>({...basic(dto),caseStatus:dto.caseStatus});
 const label={unchanged:'未變更',saved:'已儲存',current:'已為指定狀態，未重複送出',failed:'儲存失敗',conflict:'資料已變更，尚未儲存',uncertain:'結果無法確認，勿重複送出',pending:'尚未送出'};
 function createFlow({client,statusClient,getContext,today,onChange=()=>{}}){
  let state={phase:'idle',dto:null,values:null,results:{},errors:null,recovery:false},epoch=0,scope='',busy=false,operation='';
  const key=()=>{const c=getContext();return c&&c.role==='CASE_MANAGER'&&c.sessionKey&&c.permissions?.includes('case.update')?JSON.stringify([c.caseId,c.sessionKey,c.permissions]):'';};
  const permission=p=>getContext()?.permissions?.includes(p)===true;
  const alive=(e,k)=>epoch===e&&scope===k&&key()===k;
  function clear(){epoch++;scope='';state={phase:'idle',dto:null,values:null,results:{},errors:null,recovery:false};}
  function snapshot(){if(scope&&scope!==key())clear();return structuredClone({...state,canStatus:!!key()&&permission(status.readPermission)&&permission(status.writePermission)&&!!state.statusRow});}
  const emit=()=>{onChange(snapshot());return snapshot();};
  function summary(){return Object.entries(state.results).map(([kind,result])=>(kind==='basic'?'基本資料':'個案狀態')+'：'+label[result.kind]+(result.detail?'（'+result.detail+'）':'')+'。').join('');}
  async function read(){
   const id=getContext().caseId;
   const [dto,rows]=await Promise.all([client.load(id),permission(status.readPermission)?statusClient.list(id):Promise.resolve(null)]);
   // Two reads may straddle a status transition. Never present a writable stale status.
   const statusRow=rows?.[0]??null;
   if(statusRow&&statusRow.status!==dto.caseStatus)throw new edit.EditError(409);
   return {dto,statusRow};
  }
  async function load(){
   if(busy)return snapshot();const k=key();if(!k){clear();state.phase='error';state.message='您沒有編輯此個案的權限。';return emit();}
   scope=k;const e=++epoch;busy=true;state={...state,phase:'loading',errors:null};emit();
   try{const loaded=await read();if(alive(e,k))state={...state,...loaded,phase:'ready',values:values(loaded.dto),recovery:false,message:'',errors:null};}
   catch(error){if(alive(e,k))state={...state,phase:state.dto?'ready':'error',recovery:true,message:summary()+'無法重新查詢個案；本次重查未送出任何修改。請稍後再按儲存變更重試。'};}
   finally{busy=false;}
   return emit();
  }
  function confirmBasicSave(){if(operation==='basic')state.results.basic={kind:'saved'};}
  function exitMessage(){
   const outcome=summary();
   const pending=operation==='basic'&&state.results.basic?.kind!=='saved'?'基本資料儲存結果無法確認，勿重複送出。':operation==='status'&&state.results.status?.kind!=='saved'?'個案狀態修改結果無法確認，勿重複送出。':'';
   return outcome+pending+'目前無法確認操作權限或重新查詢結果，請重新登入並查詢確認。';
  }
  function failure(kind,error){
   const result=error?.confirmed?{kind:'saved',detail:'重新查詢失敗'}:{kind:error?.status===409?'conflict':error?.uncertain||!error?.status?'uncertain':'failed'};
   state.results[kind]=result;
   if(error?.confirmed||result.kind==='conflict'||result.kind==='uncertain')state.recovery=true;
  }
  async function save(input){
   if(busy||state.phase!=='ready'||state.recovery||!key())return snapshot();
   const normalized=edit.validate({...input,revision:state.dto.revision},today());
   const basicDirty=!equal(normalized.value,basic(state.dto)),statusDirty=input.caseStatus!==state.dto.caseStatus;
   const errors=basicDirty?normalized.errors:{};
   if(statusDirty&&(!snapshot().canStatus||status.targets[state.statusRow.status]!==input.caseStatus))errors.status='目前不允許此個案狀態轉換，請確認可用選項。';
   if(Object.keys(errors).length){state={...state,errors,message:'請確認欄位後再儲存。'};return emit();}
   const k=scope,e=epoch,id=getContext().caseId,desired=input.caseStatus;
   state={...state,phase:'saving',errors:null,values:{...(basicDirty?basic(normalized.value):basic(state.dto)),caseStatus:desired},results:{basic:{kind:basicDirty?'pending':'unchanged'},status:{kind:statusDirty?'pending':'unchanged'}},message:''};
   busy=true;emit();
   try{
    if(basicDirty){
     operation='basic';
     try{const dto=await client.save(id,normalized.value);if(!alive(e,k))return snapshot();state.dto=dto;state.results.basic={kind:'saved'};state.values={...values(dto),caseStatus:statusDirty?desired:dto.caseStatus};if(state.statusRow)state.statusRow={...state.statusRow,status:dto.caseStatus};}
     catch(error){if(!alive(e,k))return snapshot();failure('basic',error);}
    }
    if(!alive(e,k))return snapshot();
    // A confirmed PUT with a failed refresh must be checked before another write.
    const basicUncertain=['uncertain'].includes(state.results.basic.kind)||state.results.basic.detail;
    if(statusDirty&&!basicUncertain){
     if(state.dto.caseStatus===desired){state.results.status={kind:'current'};state.values.caseStatus=desired;}
     else if(status.targets[state.statusRow?.status]!==desired){failure('status',new edit.EditError(409));}
     else{
      operation='status';
      try{
       await statusClient.mutate(id,'update',state.statusRow,{newStatus:desired,reason:null});
       if(!alive(e,k))return snapshot();state.results.status={kind:'saved'};state.values.caseStatus=desired;
       const previous=state.dto;
       try{
        const loaded=await read();if(!alive(e,k))return snapshot();state.dto=loaded.dto;state.statusRow=loaded.statusRow;
        if(['saved','unchanged'].includes(state.results.basic.kind))state.values=values(loaded.dto);
        else if(!equal(basic(previous),basic(loaded.dto)))state.recovery=true;
       }catch{if(!alive(e,k))return snapshot();state.results.status.detail='重新查詢失敗';state.recovery=true;}
      }catch(error){if(!alive(e,k))return snapshot();failure('status',error);}
     }
    }
    if(alive(e,k)){
     state.phase='ready';state.message=summary();
     if(state.recovery)state.message+='再次按儲存變更時，會先確認並重新查詢；不會重複送出已成功的修改。';
    }
   }finally{busy=false;operation='';}
   return emit();
  }
  async function recover(){const prior=summary();await load();if(state.phase==='ready'&&!state.recovery){state.results={};state.message=prior+'已重新查詢最新資料，請確認後再編輯並儲存。';}return emit();}
  return Object.freeze({load,save,recover,snapshot,clear,confirmBasicSave,exitMessage});
 }
 return Object.freeze({createFlow});
});
