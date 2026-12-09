'use strict';
// Synthetic scoped search fixture only. No production Host, accounts, database or shared cases.
const records=Array.from({length:63},(_,i)=>({caseId:'20000000-0000-4000-8000-'+String(i+1).padStart(12,'0'),caseCode:'SYNTH-'+String(i+1).padStart(3,'0'),childName:'王測'+String(i).padStart(2,'0')+'安',birthDate:'2021-05-12',sex:'UNKNOWN',nationalId:null,address:null,caseStatus:['NEW','TO_CONTACT','APPOINTED','WAITING_FORM','FORM_COMPLETED','COMPLETED'][i%6],revision:1,createdAtUtc:'2026-12-01T00:00:00Z',updatedAtUtc:new Date(Date.UTC(2026,11,9)-Math.floor(i/3)*60000).toISOString()}));
records[55]={...records[55],caseCode:'SYNTH A&B+%_#中文',childName:'特別名稱'};
const masked=name=>{const a=Array.from(name.trim());return a.length<2?'○':a.length===2?a[0]+'○':a[0]+'○'.repeat(a.length-2)+a.at(-1);};
const groups={'pending-contact':['NEW','TO_CONTACT'],'in-progress':['APPOINTED','WAITING_FORM','FORM_COMPLETED'],completed:['COMPLETED']};
function setup(kind='manager',options={}){
 const source=records.map(r=>({...r}));
 if(options.long){source[0].childName='歐'+ '長'.repeat(60)+'安';source[0].caseCode='CASE-'+ 'LONG-CODE-'.repeat(25);}
 let status=0,delay=async()=>{},pageShrink=false;const calls=[];
 const scope=()=>source.slice(0,options.count??source.length).filter((r,i)=>kind==='manager'||(kind==='doctor'?i%2===0:i%3===0));
 const query=q=>{const term=(q.search||'').trim().toLowerCase();return scope().filter(r=>(q.filter==='all'||groups[q.filter]?.includes(r.caseStatus))&&(!term||r.caseCode.toLowerCase().includes(term)||masked(r.childName).toLowerCase().includes(term))).sort((a,b)=>b.updatedAtUtc.localeCompare(a.updatedAtUtc)||a.caseId.localeCompare(b.caseId));};
 async function respond(q){calls.push({...q});await delay(q);if(status)return {status,body:{code:'SYNTHETIC_ERROR',message:'SECRET'}};const page=Number(q.page),pageSize=Number(q.pageSize),all=query(q);const selected=pageShrink?all.slice(0,2):all;return {status:200,body:{items:selected.slice((page-1)*pageSize,page*pageSize),totalCount:selected.length,page,pageSize}};}
 return {records:source,calls,scope,query,respond,setCount:v=>options.count=v,setStatus:v=>status=v,setDelay:v=>delay=v,setShrink:v=>pageShrink=v};
}
module.exports={records,masked,groups,setup};
