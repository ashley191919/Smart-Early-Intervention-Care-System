(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-api.js"):root.MedicalApi);if(common)module.exports=value;else root.MedicalContactRecordsCandidate=value;})(typeof window==="object"?window:globalThis,function(api){
 "use strict";
 const methods={phone:'PHONE',sms:'SMS',other:'OTHER'},targets={'primary-contact':'PRIMARY_CONTACT','other-family':'OTHER_FAMILY'},results={contacted:'CONTACTED','no-answer':'NO_ANSWER','needs-follow-up':'NEEDS_FOLLOW_UP'};
 const date=x=>typeof x==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(x)&&x>='1000-01-01'&&Number.isFinite(Date.parse(x+'T00:00:00Z'))&&new Date(x+'T00:00:00Z').toISOString().slice(0,10)===x;
 const time=x=>typeof x==='string'&&/^([01]\d|2[0-3]):[0-5]\d$/.test(x);
 function validate(input){const errors={},value={contactDate:input?.contactDate,contactTime:input?.contactTime,contactMethod:methods[input?.contactMethod],contactTarget:targets[input?.contactTarget],contactResult:results[input?.contactResult],note:typeof input?.note==='string'?input.note.trim():''};
  if(!date(value.contactDate))errors.contactDate='請輸入有效聯絡日期。';if(!time(value.contactTime))errors.contactTime='請輸入有效聯絡時間。';
  for(const key of ['contactMethod','contactTarget','contactResult'])if(!value[key])errors[key]='請選擇有效選項。';
  if(!value.note||input.note.length>500)errors.contactNote='聯絡紀錄為必填，最多 500 字。';
  return {ok:Object.keys(errors).length===0,value,errors};
 }
 class ContactError extends Error{constructor(status,uncertain=false){super(({400:'請確認聯絡紀錄欄位。',401:'登入已逾時，請重新登入。',403:'您沒有此個案聯絡紀錄的操作權限。',404:'找不到可存取的個案。',409:'資料狀態已變更，請先重新查核。',429:'操作過於頻繁，請稍後再試。'})[status]||(uncertain?'無法確認儲存結果，請先查核，勿重複送出。':'暫時無法載入聯絡紀錄，請稍後重試。'));this.status=status;this.uncertain=uncertain;}}
 function dto(value,caseId){
  const utc=x=>typeof x==='string'&&/^\d{4}-\d{2}-\d{2}T(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?Z$/.test(x)&&date(x.slice(0,10))&&Number.isFinite(Date.parse(x));
  if(!value||!api.uuid(value.contactRecordId)||value.caseId!==caseId||!date(value.contactDate)||!time(value.contactTime)||!Object.values(methods).includes(value.contactMethod)||!Object.values(targets).includes(value.contactTarget)||!Object.values(results).includes(value.contactResult)||typeof value.note!=='string'||!value.note.trim()||value.note.length>500||!api.uuid(value.createdByUserId)||!api.uuid(value.updatedByUserId)||!utc(value.createdAtUtc)||!utc(value.updatedAtUtc))throw new ContactError(0);
  return Object.fromEntries(['contactRecordId','caseId','contactDate','contactTime','contactMethod','contactTarget','contactResult','note','createdByUserId','createdAtUtc','updatedByUserId','updatedAtUtc'].map(k=>[k,value[k]]));
 }
 function createClient({cookieFetch,allowCandidateRequests=false}={}){
  async function request(caseId,page,pageSize,body){
   if(!allowCandidateRequests||typeof cookieFetch!=='function'||!api.uuid(caseId))throw new ContactError(403);
   if(!body&&(!Number.isInteger(page)||page<1||page>100000||!Number.isInteger(pageSize)||pageSize<1||pageSize>100))throw new ContactError(400);
   const url=`/api/cases/${caseId}/contact-records`+(body?'':`?page=${page}&pageSize=${pageSize}`);
   let response;try{response=await cookieFetch(url,{method:body?'POST':'GET',headers:{Accept:'application/json',...(body?{'Content-Type':'application/json'}:{})},...(body?{body:JSON.stringify(body)}:{}),cache:'no-store',redirect:'error'});}catch{throw new ContactError(0,!!body);}
   if(response.status!==(body?201:200))throw new ContactError(response.status,!!body&&(response.status>=500||response.status<400));
   try{if(!response.headers.get('content-type')?.includes('application/json'))throw Error();const value=await response.json();
    if(body){const record=dto(value,caseId);if(Object.keys(body).some(k=>record[k]!==body[k]))throw Error();return record;}
    if(!Array.isArray(value)||value.length>pageSize)throw Error();const records=value.map(v=>dto(v,caseId));if(new Set(records.map(r=>r.contactRecordId)).size!==records.length)throw Error();return records;
   }catch{throw new ContactError(0,!!body);}
  }
  return Object.freeze({list:(id,page=1,size=20)=>request(id,page,size),create:(id,value)=>request(id,0,0,Object.fromEntries(['contactDate','contactTime','contactMethod','contactTarget','contactResult','note'].map(k=>[k,value[k]])))});
 }
 function createFlow({client,getContext,pageSize=20}){
  let state={phase:'idle',rows:[],page:1,writePhase:'idle'},version=0,scope='',writing=false,readVersion=0;
  const key=()=>{const c=getContext();return c&&(!Array.isArray(c.permissions)||c.permissions.includes('case.contact_record.read'))&&api.uuid(c.caseId)&&['CASE_MANAGER','MEDICAL_STAFF'].includes(c.role)&&typeof c.sessionKey==='string'&&c.sessionKey?JSON.stringify([c.caseId,c.sessionKey,c.role]):'';};
  function clear(){version++;readVersion++;scope='';state={phase:'idle',rows:[],page:1,writePhase:'idle'};}
  function snapshot(){if(scope&&key()!==scope)clear();return {...state,rows:state.rows.map(x=>({...x}))};}
  async function load(page=1){
   snapshot();if(writing)return snapshot();const k=key();if(!k){clear();state={...state,phase:'error',message:new ContactError(403).message};return snapshot();}
   scope=k;const v=version,r=++readVersion,id=getContext().caseId;state={...state,phase:'loading',rows:[],page,message:null};
   try{const rows=await client.list(id,page,pageSize);if(v===version&&r===readVersion&&key()===k)state={...state,phase:rows.length?'ready':'empty',rows};}
   catch(e){if(v===version&&r===readVersion&&key()===k)state={...state,phase:'error',rows:[],status:e.status||0,message:e instanceof ContactError?e.message:new ContactError(0).message};}
   return snapshot();
  }
  async function create(input){
   snapshot();if(Array.isArray(getContext()?.permissions)&&!getContext().permissions.includes('case.contact_record.create'))return snapshot();if(writing||!key()||state.writePhase==='uncertain'||state.writePhase==='saved'||!['ready','empty'].includes(state.phase))return snapshot();
   const check=validate(input);if(!check.ok){state={...state,errors:check.errors};return snapshot();}
   const k=key(),v=version,id=getContext().caseId;scope=k;writing=true;readVersion++;state={...state,writePhase:'saving',writeMessage:null,errors:null};
   let saved=false;
   try{await client.create(id,check.value);if(v===version&&key()===k){saved=true;state={...state,writePhase:'saved',writeMessage:'聯絡紀錄已由服務確認，正在重新查詢。'};}}
   catch(e){if(v===version&&key()===k){const uncertain=!(e instanceof ContactError)||e.uncertain;state={...state,writePhase:uncertain?'uncertain':'error',writeStatus:e.status||0,writeMessage:e instanceof ContactError?e.message:new ContactError(0,true).message};if([401,403,404].includes(e.status))state={...state,rows:[],phase:'error'};}}
   finally{writing=false;}
   if(saved){await load(1);if(v===version&&key()===k)state={...state,writeMessage:state.phase==='error'?'已保存，但重新查詢失敗，請重新載入紀錄。':'聯絡紀錄已保存，並已重新查詢。'};}
   return snapshot();
  }
  function newRecord(){snapshot();if(writing||state.writePhase==='uncertain')return false;state={...state,writePhase:'idle',errors:null,writeMessage:null};return true;}
  function clearError(field){if(state.errors){const errors={...state.errors};delete errors[field];state={...state,errors:Object.keys(errors).length?errors:null};}}
  return Object.freeze({load,create,snapshot,clear,newRecord,clearError,pageSize});
 }
 return Object.freeze({validate,dto,createClient,createFlow,ContactError});
});
