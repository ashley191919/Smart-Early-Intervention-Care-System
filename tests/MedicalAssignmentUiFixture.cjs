'use strict';
// Isolated in-memory AssignmentSet and qualified Directory fixture. Never proxies a production API.
const base=require('./MedicalBasicTabFixture.cjs');
function create(options={}){
 const f=base.create(options),id=f.record.caseId,actor='30000000-0000-4000-8000-000000000001',utc='2026-12-10T01:00:00Z';
 if(options.read!==false)f.permissions.push('case.assignment.read');if(options.manage!==false)f.permissions.push('case.assignment.manage');
 let revision=0,sequence=0,denied=false,writeFailure=0,readFailure=0;const history=[],calls=[];
 const people=Array.from({length:options.paged?21:2},(_,index)=>({userId:'90000000-0000-4000-8000-'+String(index+1).padStart(12,'0'),displayName:options.paged?'人員'+String(index+1).padStart(2,'0')+(index===0||index%2===0&&index!==20?'醫師':'治療師'):index===0?'王醫師':'林治療師',professionalType:index===0||index%2===0&&index!==20?'DOCTOR':'THERAPIST',specialty:index===0||index%2===0&&index!==20?'兒童發展':'語言治療師',active:true,qualified:true,organization:'same',role:'MEDICAL_STAFF'}));
 if(options.long){people[0].displayName='王'+'長'.repeat(120);people[1].specialty='正式專業名稱'.repeat(70);}
 if(options.inactive)people[1].active=false;if(options.allInactive)people.forEach(person=>person.active=false);if(options.missing)people[1].specialty='';
 const ineligible=[{...people[0],userId:'90000000-0000-4000-8000-000000000090',displayName:'外院人員',organization:'foreign'},{...people[0],userId:'90000000-0000-4000-8000-000000000091',displayName:'不具資格人員',qualified:false},{...people[0],userId:'90000000-0000-4000-8000-000000000092',displayName:'非醫護角色',role:'CASE_MANAGER'}];
 const profiles=[...people,...ineligible],eligible=p=>p.organization==='same'&&p.role==='MEDICAL_STAFF'&&p.active&&p.qualified&&['DOCTOR','THERAPIST'].includes(p.professionalType)&&!!p.displayName.trim()&&!!p.specialty.trim();
 const guid=()=> '80000000-0000-4000-8000-'+String(++sequence).padStart(12,'0');
 function item(userId,rev){return {assignmentId:guid(),evaluatorUserId:userId,assignedByUserId:actor,assignedAtUtc:utc,assignedRevision:rev,revokedByUserId:null,revokedAtUtc:null,revokedRevision:null};}
 function current(){return history.filter(row=>row.revokedAtUtc===null);}
 function data(){return {caseId:id,revision,current:current(),history};}
 if(!options.empty){revision=1;for(const p of options.allCurrent?people:[people[0],people.at(-1)])history.push(item(p.userId,1));}
 if(options.historyMissing){if(!revision)revision=1;const row=item('90000000-0000-4000-8000-000000000099',1);revision++;Object.assign(row,{revokedByUserId:actor,revokedAtUtc:utc,revokedRevision:revision});history.push(row);}
 const result=(status,body={})=>({status,body:structuredClone(body)}),respond=f.respond;
 f.respond=(pathname,method='GET',body=null,query=new URLSearchParams())=>{
  calls.push({pathname,method,body,query:Object.fromEntries(query)});
  if(pathname==='/api/auth/csrf')return result(200,{requestToken:'synthetic-assignment-csrf'});
  if(denied&&pathname.startsWith('/api/cases/'))return result(403);
  if(!pathname.includes('/assessment-assignments'))return respond(pathname,method);
  if(!pathname.startsWith('/api/cases/'+id+'/'))return result(404);
  if(options.role&&options.role!=='CASE_MANAGER'||options.read===false||method!=='GET'&&options.manage===false)return result(403);
  if(method==='GET'){
   if(readFailure)return result(readFailure);
   if(pathname.endsWith('/candidates')){const term=query.get('search')||'',page=+(query.get('page')||1),size=+(query.get('pageSize')||20);const matches=profiles.filter(eligible).filter(p=>[p.displayName,p.specialty,p.professionalType].some(value=>value.includes(term))).sort((a,b)=>a.displayName<b.displayName?-1:a.displayName>b.displayName?1:a.userId.localeCompare(b.userId));return result(200,matches.slice((page-1)*size,page*size).map(p=>Object.fromEntries(['userId','displayName','professionalType','specialty'].map(key=>[key,p[key]]))));}
   return result(200,pathname.endsWith('/history')?{caseId:id,revision,history}:data());
  }
  if(writeFailure)return result(writeFailure);if(body.expectedRevision!==revision)return result(409);
  let desired;
  if(pathname.endsWith('/revoke')){const row=current().find(row=>pathname.endsWith('/'+row.assignmentId+'/revoke'));if(!row)return result(409);desired=current().filter(p=>p.assignmentId!==row.assignmentId).map(p=>p.evaluatorUserId);}
  else if(method==='POST'){if(current().some(row=>row.evaluatorUserId===body.evaluatorUserId))return result(409);desired=[...current().map(row=>row.evaluatorUserId),body.evaluatorUserId];}
  else desired=body.evaluatorUserIds;
  if(!Array.isArray(desired)||new Set(desired).size!==desired.length)return result(400);
  if(desired.some(userId=>!profiles.some(p=>p.userId===userId&&eligible(p))))return result(400);
  const previous=current().map(row=>row.evaluatorUserId);if([...desired].sort().join()!==[...previous].sort().join()){
   revision++;for(const row of current())if(!desired.includes(row.evaluatorUserId))Object.assign(row,{revokedByUserId:actor,revokedAtUtc:utc,revokedRevision:revision});for(const userId of desired)if(!previous.includes(userId))history.push(item(userId,revision));
  }
  return result(200,data());
 };
 return {...f,people,profiles,history,calls,data,conflict(){const other=profiles.find(p=>eligible(p)&&!current().some(row=>row.evaluatorUserId===p.userId));revision++;if(other)history.push(item(other.userId,revision));else{const row=current().at(-1);if(row)Object.assign(row,{revokedByUserId:actor,revokedAtUtc:utc,revokedRevision:revision});}},deny(){denied=true;},setRead:status=>readFailure=status,setWrite:status=>writeFailure=status,canEvaluatorReadCase:userId=>current().some(row=>row.evaluatorUserId===userId)&&profiles.some(p=>p.userId===userId&&eligible(p))};
}
module.exports={create};
