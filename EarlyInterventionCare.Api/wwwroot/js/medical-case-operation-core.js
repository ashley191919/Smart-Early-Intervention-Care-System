(function(root,factory){const common=typeof module==="object"&&module.exports;const value=factory(common?require("./medical-api.js"):root.MedicalApi);if(common)module.exports=value;else root.MedicalCaseOperationCore=value;})(typeof window==="object"?window:globalThis,function(api){
 "use strict";
 const date=x=>typeof x==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(x)&&x>='1000-01-01'&&Number.isFinite(Date.parse(x+'T00:00:00Z'))&&new Date(x+'T00:00:00Z').toISOString().slice(0,10)===x;
 const utc=x=>typeof x==='string'&&/^\d{4}-\d{2}-\d{2}T(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?Z$/.test(x)&&date(x.slice(0,10))&&Number.isFinite(Date.parse(x));
 const today=()=>{const parts=new Intl.DateTimeFormat('en',{timeZone:'Asia/Taipei',year:'numeric',month:'2-digit',day:'2-digit'}).formatToParts(new Date());const part=t=>parts.find(p=>p.type===t).value;return part('year')+'-'+part('month')+'-'+part('day');};
 const revision=x=>Number.isInteger(x)&&x>=1&&x<=4294967295;
 const optional=x=>x===null||typeof x==='string'&&x.length<=500;
 const audit=x=>api.uuid(x.createdByUserId)&&api.uuid(x.updatedByUserId)&&utc(x.createdAtUtc)&&utc(x.updatedAtUtc);
 class OperationError extends Error{constructor(status,uncertain=false,fields=null){super(({400:'請確認欄位內容。',401:'登入已逾時，請重新登入。',403:'您沒有此個案的操作權限。',404:'找不到可存取的個案或紀錄。',409:'資料已變更或不允許此操作，請重新載入確認。',429:'操作過於頻繁，請稍後重試。'})[status]||(uncertain?'無法確認保存結果，請先查核，勿重複送出。':'暫時無法載入資料，請稍後重試。'));this.status=status;this.uncertain=uncertain;this.fields=fields;}}
 const invalid=()=>{throw new OperationError(0);};
 function createRequest({cookieFetch,enabled=false}={}){return async(path,{method='GET',body,expected=200}={})=>{
  if(!enabled||typeof cookieFetch!=='function'||!/^\/api\/cases\/[0-9a-f-]{36}(?:[/?]|$)/i.test(path))throw new OperationError(403);
  let response;try{response=await cookieFetch(path,{method,headers:{Accept:'application/json',...(body!==undefined?{'Content-Type':'application/json'}:{})},...(body!==undefined?{body:JSON.stringify(body)}:{}),cache:'no-store',redirect:'error'});}catch{throw new OperationError(0,method!=='GET');}
  if(response.status!==expected)throw new OperationError(response.status,method!=='GET'&&(response.status>=500||response.status<400));
  try{if(!response.headers.get('content-type')?.toLowerCase().includes('application/json'))throw Error();return await response.json();}catch{throw new OperationError(0,method!=='GET');}
 };}
 function createStore({client,getContext,readPermission,writePermission,onChange=()=>{},onSaved=()=>{}}){
  let state={phase:'idle',rows:[],page:1,writePhase:'idle'},epoch=0,read=0,scope='',busy=false;
  const key=()=>{const c=getContext();return c&&api.uuid(c.caseId)&&['CASE_MANAGER','MEDICAL_STAFF'].includes(c.role)&&typeof c.sessionKey==='string'&&c.sessionKey&&Array.isArray(c.permissions)?JSON.stringify([c.caseId,c.sessionKey,c.role,[...c.permissions].sort()]):'';};
  const permitted=p=>getContext()?.permissions?.includes(p)===true;
  function clear(){epoch++;read++;scope='';state={phase:'idle',rows:[],page:1,writePhase:'idle'};}
  function snapshot(){if(scope&&key()!==scope)clear();return structuredClone(state);}
  const emit=()=>{onChange(snapshot());return snapshot();};
  async function load(page=1){snapshot();if(busy)return snapshot();if(!key()||!permitted(readPermission)){clear();state={...state,phase:'error',status:403,message:new OperationError(403).message};return emit();}
   if(!Number.isInteger(page)||page<1||page>100000){state={...state,message:new OperationError(400).message};return emit();}
   scope=key();const k=scope,e=epoch,r=++read;state={...state,phase:'loading',rows:[],page,message:null};emit();
   try{const rows=await client.list(getContext().caseId,page);if(e===epoch&&r===read&&key()===k){state={...state,rows,phase:rows.length?'ready':'empty',message:null};if(state.writePhase==='conflict'||state.writePhase==='confirmed')state.writePhase='idle';}}
   catch(error){if(e===epoch&&r===read&&key()===k)state={...state,phase:'error',rows:[],status:error.status||0,message:error instanceof OperationError?error.message:new OperationError(0).message};}
   return emit();
  }
  async function mutate(action,id,input){snapshot();if(busy||!['ready','empty'].includes(state.phase)||['uncertain','conflict','confirmed'].includes(state.writePhase))return snapshot();
   if(!key()||!permitted(writePermission)){state={...state,writePhase:'error',writeStatus:403,writeMessage:new OperationError(403).message};return emit();}
   const row=id?state.rows.find(x=>client.id(x)===id):null;if(id&&!row){state={...state,writePhase:'error',writeStatus:404,writeMessage:new OperationError(404).message};return emit();}
   const k=key(),e=epoch;busy=true;read++;state={...state,writePhase:'saving',writeMessage:null,fields:null,lastConfirmed:false};emit();let confirmed=false;
   try{await client.mutate(getContext().caseId,action,row,input);if(e===epoch&&key()===k){confirmed=true;state={...state,writePhase:'confirmed',lastConfirmed:true,writeMessage:'服務已確認保存，正在重新查詢。'};}}
   catch(error){if(e===epoch&&key()===k){const uncertain=!(error instanceof OperationError)||error.uncertain;state={...state,writePhase:uncertain?'uncertain':error.status===409?'conflict':'error',fields:error.fields||null,writeStatus:error.status||0,writeMessage:error instanceof OperationError?error.message:new OperationError(0,true).message};if([401,403,404].includes(error.status))state={...state,phase:'error',rows:[]};}}
   finally{busy=false;}
   if(confirmed){try{onSaved({caseId:getContext().caseId,action});}catch{}await load(1);if(e===epoch&&key()===k)state={...state,lastConfirmed:true,writeMessage:state.phase==='error'?'已保存，但重新查詢失敗；請重新載入查核。':'已保存，並已重新載入資料。'};}
   return emit();
  }
  function clearField(field){if(state.fields){const fields={...state.fields};delete fields[field];state={...state,fields:Object.keys(fields).length?fields:null};emit();}}
  return Object.freeze({load,mutate,snapshot,clear,clearField,canWrite:()=>!!key()&&permitted(writePermission)});
 }
 function lifecycle(doc,clear){const targets=[doc,doc.defaultView],names=['staff-permissions-changed','medical-case-context-changed','pagehide'];targets.forEach(t=>names.forEach(n=>t.addEventListener(n,clear)));return ()=>targets.forEach(t=>names.forEach(n=>t.removeEventListener(n,clear)));}
 return Object.freeze({uuid:api.uuid,date,utc,today,revision,optional,audit,OperationError,invalid,createRequest,createStore,lifecycle});
});
