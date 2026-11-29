const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');const fs=require('node:fs');const path=require('node:path');
const ids={task:'11111111-1111-4111-8111-111111111111',version:'22222222-2222-4222-8222-222222222222',response:'33333333-3333-4333-8333-333333333333',consent:'44444444-4444-4444-8444-444444444444'};
function load(file,name){const window={};vm.runInNewContext(fs.readFileSync(path.join(__dirname,'../EarlyInterventionCare.Api/wwwroot/js',file),'utf8'),{window,localStorage:{getItem(){throw Error('localStorage must not be read');},setItem(){throw Error('localStorage must not be written');}}});return window[name];}
const consent=load('parent-consent-client.js','EarlyCareParentConsentClient');
const form=load('parent-questionnaire-client.js','EarlyCareParentQuestionnaireClient');
const document={documentVersionId:ids.version,title:'合成測試同意書',content:'合成測試本文',contentHash:'A'.repeat(64),scopeCode:'ACCOUNT',version:'test'};
const target={caseId:null,consentId:null,dataUseDecision:'UNDECIDED',teacherParticipation:'UNDECIDED'};
const initial=(revision,respondentRelationship='FATHER')=>({taskId:ids.task,questionnaireVersionId:ids.version,revision,respondentRelationship,respondentName:null,filledOn:null,observation:null,updatedAtUtc:null,answers:[],taskStatus:'PENDING'});
const input={questionnaireVersionId:ids.version,respondentName:'虛構家長',filledOn:'2026-10-22',respondentRelationship:'FATHER',answers:[{questionId:'Q1',optionValue:'0'}],observation:''};
const saved=(rev,relationship='FATHER',payload=input)=>({...initial(rev,relationship),...payload,revision:rev,respondentRelationship:relationship,taskStatus:'IN_PROGRESS',updatedAtUtc:'2026-11-29T00:00:00Z'});
const receipt={taskId:ids.task,questionnaireVersionId:ids.version,responseId:ids.response,taskStatus:'SUBMITTED',replayed:false,submittedAtUtc:'2026-10-22T00:00:00Z'};

test('consent bootstrap uses server state, not browser acceptance',async()=>{const c=consent.create(async p=>{assert.equal(p,'/api/parent/consent/context');return {document,targets:[target]};},()=>ids.consent);assert.equal((await c.load()).targets[0].teacherParticipation,'UNDECIDED');});
function consentReceipt(body){return {consentId:ids.consent,...body,recordedAtUtc:'2026-11-29T00:00:00Z',replayed:false};}
test('consent accepts all three teacher states without inventing actor or organization',async()=>{for(const choice of ['UNDECIDED','AGREED','DECLINED']){let sent;const c=consent.create(async(p,o)=>{sent=JSON.parse(o.body);return consentReceipt(sent);},()=>ids.response);await c.save(document,target,'AGREED',choice);assert.equal(sent.teacherParticipation,choice);assert.equal(sent.actorUserId,undefined);assert.equal(sent.organizationId,undefined);}});
test('consent dropped request retries same id, never auto retries',async()=>{let calls=0,key;const c=consent.create(async(p,o)=>{const body=JSON.parse(o.body);calls++;if(!key)key=body.requestId;assert.equal(body.requestId,key);if(calls===1)throw Error('disconnect');return consentReceipt(body);},()=>ids.response);await assert.rejects(c.save(document,target,'AGREED','DECLINED'));assert.equal(calls,1);await c.save(document,target,'AGREED','DECLINED');assert.equal(calls,2);});
test('consent uncertain outcome cannot silently change a pending decision',async()=>{let calls=0;const c=consent.create(async()=>{calls++;throw Error('disconnect');},()=>ids.response);await assert.rejects(c.save(document,target,'AGREED','UNDECIDED'));await assert.rejects(c.save(document,target,'AGREED','AGREED'),/上次/);assert.equal(calls,1);});
test('consent malformed server receipt does not count as acceptance',async()=>{const c=consent.create(async()=>({consentId:ids.consent,documentVersionId:'wrong'}),()=>ids.response);await assert.rejects(c.save(document,target,'AGREED','DECLINED'),/保存結果/);});
test('consent unconfigured or empty scope never falls back to UI text',async()=>{const c=consent.create(async()=>({document,targets:[]}),()=>ids.response);await assert.rejects(c.load(),/適用/);});
test('CASE consent rejects missing scope identifiers',async()=>{const c=consent.create(async()=>({document:{...document,scopeCode:'CASE'},targets:[target]}),()=>ids.response);await assert.rejects(c.load());});

test('consent rejects incomplete documents and unverifiable saved decisions',async()=>{
 for(const bad of [{...document,title:''},{...document,version:''},{...document,documentVersionId:'00000000-0000-0000-0000-000000000000'}]){
  const c=consent.create(async()=>({document:bad,targets:[target]}),()=>ids.response);
  await assert.rejects(c.load(),/適用/);
 }
 for(const bad of [{...target,dataUseDecision:'AGREED'},{...target,consentId:'invalid'}]){
  const c=consent.create(async()=>({document,targets:[bad]}),()=>ids.response);
  await assert.rejects(c.load(),/適用/);
 }
});
test('consent rejects duplicate targets instead of asking twice for one scope',async()=>{
 const c=consent.create(async()=>({document,targets:[target,target]}),()=>ids.response);
 await assert.rejects(c.load(),/適用/);
});
test('consent requires a real UTC receipt timestamp and replay status',async()=>{
 for(const broken of [{recordedAtUtc:undefined},{recordedAtUtc:'invalidZ'},{recordedAtUtc:'2026-11-29T00:00:00'},
  {replayed:undefined},{replayed:'true'},{consentId:'00000000-0000-0000-0000-000000000000'}]){
  const c=consent.create(async(p,o)=>({...consentReceipt(JSON.parse(o.body)),...broken}),()=>ids.response);
  await assert.rejects(c.save(document,target,'AGREED','DECLINED'),/保存結果/);
 }
});
test('consent sends only one request while a save is in flight',async()=>{
 let release,calls=0;
 const c=consent.create(async(p,o)=>{calls++;await new Promise(resolve=>{release=resolve;});return consentReceipt(JSON.parse(o.body));},()=>ids.response);
 const first=c.save(document,target,'AGREED','UNDECIDED');
 await assert.rejects(c.save(document,target,'AGREED','UNDECIDED'),{code:'CONSENT_REQUEST_IN_PROGRESS'});
 assert.equal(calls,1);release();await first;
});
test('changed consent version requires an explicit fresh load before another save',async()=>{
 let calls=0,keys=0;
 const updated={...document,documentVersionId:ids.response,version:'test-2',contentHash:'B'.repeat(64)};
 const c=consent.create(async(p,o)=>{
  if(!o)return {document:updated,targets:[target]};
  calls++;if(calls===1)throw Object.assign(new Error('changed'),{status:409,code:'CONSENT_VERSION_CHANGED'});
  return consentReceipt(JSON.parse(o.body));
 },()=>++keys===1?ids.consent:ids.response);
 await assert.rejects(c.save(document,target,'AGREED','DECLINED'),{code:'CONSENT_VERSION_CHANGED'});
 await assert.rejects(c.save(updated,target,'AGREED','DECLINED'),{code:'CONSENT_VERSION_CHANGED'});
 assert.equal(calls,1);const loaded=await c.load();
 const saved=await c.save(loaded.document,loaded.targets[0],'AGREED','DECLINED');
 assert.equal(saved.documentVersionId,ids.response);assert.equal(calls,2);
});

test('draft revision must be loaded before write',async()=>{let calls=0;const c=form.create(async()=>{calls++;throw Error('unavailable');},()=>ids.response);await assert.rejects(c.draft(ids.task));await assert.rejects(c.save(ids.task,input),/先重新載入/);assert.equal(calls,1);});
test('full unsigned draft revision precision is preserved',async()=>{let sent;const c=form.create(async(p,o)=>{if(!o)return initial('9007199254740993');sent=JSON.parse(o.body);return saved('9007199254740994');},()=>ids.response);await c.draft(ids.task);await c.save(ids.task,input);assert.equal(sent.expectedRevision,'9007199254740993');});
test('numeric, leading zero or oversized revisions are rejected',async()=>{for(const rev of [0,'00','01','18446744073709551616','-1']){const c=form.create(async()=>initial(rev),()=>ids.response);await assert.rejects(c.draft(ids.task));}});
test('409 blocks another save until explicit successful reload',async()=>{let writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('1');writes++;throw Object.assign(Error('conflict'),{status:409});},()=>ids.response);await c.draft(ids.task);await assert.rejects(c.save(ids.task,input));await assert.rejects(c.save(ids.task,input));assert.equal(writes,1);await c.draft(ids.task);await assert.rejects(c.save(ids.task,input));assert.equal(writes,2);});
test('503 blocks uncertain draft writes until an explicit server reload',async()=>{let writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('2');writes++;assert.equal(JSON.parse(o.body).expectedRevision,'2');throw Object.assign(Error('unavailable'),{status:503});},()=>ids.response);await c.draft(ids.task);await assert.rejects(c.save(ids.task,input));assert.equal(writes,1);await assert.rejects(c.save(ids.task,input));assert.equal(writes,1);await c.draft(ids.task);await assert.rejects(c.save(ids.task,input));assert.equal(writes,2);});
test('submit retry preserves original idempotency key and payload',async()=>{let calls=0,first;const c=form.create(async(p,o)=>{if(!o)return initial('0');calls++;if(!first)first={body:o.body,key:o.headers['Idempotency-Key']};assert.equal(o.body,first.body);assert.equal(o.headers['Idempotency-Key'],first.key);if(calls===1)throw Object.assign(Error('disconnect'),{status:0});return receipt;},()=>ids.response);await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));assert.equal(calls,1);assert.equal((await c.submit(ids.task,input)).taskStatus,'SUBMITTED');});
test('uncertain submit blocks changed answers and subsequent draft save',async()=>{let calls=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');calls++;throw Object.assign(Error('unavailable'),{status:503});},()=>ids.response);await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));await assert.rejects(c.submit(ids.task,{...input,respondentName:'changed'}),/上次提交/);await assert.rejects(c.save(ids.task,input),/提交結果/);assert.equal(calls,1);});
test('duplicate in-flight submission sends one request',async()=>{let finish,calls=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');calls++;return new Promise(r=>finish=r);},()=>ids.response);await c.draft(ids.task);const first=c.submit(ids.task,input);await assert.rejects(c.submit(ids.task,input),/正在儲存/);assert.equal(calls,1);finish(receipt);await first;});
test('400 rejected submission can be corrected with a new intent',async()=>{let calls=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');calls++;if(calls===1)throw Object.assign(Error('invalid'),{status:400});return receipt;},()=>ids.response);await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));await c.submit(ids.task,{...input,respondentName:'修正姓名'});assert.equal(calls,2);});
test('receipt must be server SUBMITTED and task/version must match',async()=>{for(const value of [{...receipt,taskStatus:'PENDING'},{...receipt,taskId:ids.version},{...receipt,submittedAtUtc:null}]){const c=form.create(async()=>value,()=>ids.response);await assert.rejects(c.receipt(ids.task));}});
test('foreign task response never advances a draft',async()=>{const c=form.create(async()=>({...initial('0'),taskId:ids.version}),()=>ids.response);await assert.rejects(c.draft(ids.task));});
test('invalid task route is rejected before calling API',async()=>{let calls=0;const c=form.create(async()=>{calls++;},()=>ids.response);await assert.rejects(c.draft('../other'));assert.equal(calls,0);});

test('malformed submit timestamp is not treated as a successful receipt',async()=>{const c=form.create(async(p,o)=>o?{...receipt,submittedAtUtc:'not-a-date'}:initial('0'),()=>ids.response);await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input),e=>e.submitOutcomeUnknown===true);await assert.rejects(c.save(ids.task,input),/提交結果/);});

test('legacy null relationship remains null and unfilled drafts save without inventing a relation',async()=>{let writes=0,sent;const c=form.create(async(p,o)=>{if(!o)return initial('7',null);writes++;sent=JSON.parse(o.body);return saved('8',null);},()=>ids.response);assert.equal((await c.draft(ids.task)).respondentRelationship,null);await c.save(ids.task,{...input,respondentRelationship:null});assert.equal(sent.respondentRelationship,null);await assert.rejects(c.submit(ids.task,{...input,respondentRelationship:null}),/關係/);assert.equal(writes,1);});

test('missing or invalid relationship in server response is not silently inferred',async()=>{for(const relation of [undefined,'ADMIN','']){const c=form.create(async()=>initial('0',relation),()=>ids.response);if(relation===undefined){const bad=initial('0');delete bad.respondentRelationship;const missing=form.create(async()=>bad,()=>ids.response);await assert.rejects(missing.draft(ids.task));}else await assert.rejects(c.draft(ids.task));}});

test('changed precheck is denied once and another save requires fresh explicit draft read',async()=>{let writes=0,reads=0;const c=form.create(async(p,o)=>{if(!o){reads++;return initial('1');}writes++;throw Object.assign(Error('資格已變更'),{status:409,code:'ACCESS_PRECHECK_CHANGED'});},()=>ids.response);await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));assert.equal(writes,1);assert.equal(reads,1);await assert.rejects(c.save(ids.task,input),/重新載入/);assert.equal(writes,1);await c.draft(ids.task);assert.equal(reads,2);assert.equal(form.isAccessInvalidation({status:409,code:'ACCESS_PRECHECK_CHANGED'}),true);assert.equal(form.isAccessInvalidation({status:409,code:'DRAFT_CONFLICT'}),false);});

test('save response that drops relationship is not counted as confirmed saved',async()=>{const c=form.create(async(p,o)=>o?{...initial('1',null),taskStatus:'IN_PROGRESS'}:initial('0'),()=>ids.response);await c.draft(ids.task);await assert.rejects(c.save(ids.task,input),e=>e.draftReloadRequired===true);});

test('unknown hash version blocks writes and new keys even after explicit draft reload, but allows authorized receipt',async()=>{
 let writes=0,keys=0,reads=0,lookups=0;
 const c=form.create(async(p,o)=>{if(p.endsWith('/receipt')){lookups++;return receipt;}if(!o){reads++;return initial('1');}writes++;throw Object.assign(Error('internal detail'),{status:409,code:'IDEMPOTENCY_VERSION_UNSUPPORTED'});},()=>{keys++;return ids.response;});
 await c.draft(ids.task);
 await assert.rejects(c.submit(ids.task,input),/目前無法確認先前提交結果，請聯絡服務人員/);
 assert.equal(writes,1);assert.equal(keys,1);assert.equal(lookups,0);
 await assert.rejects(c.submit(ids.task,input));
 await assert.rejects(c.submit(ids.task,{...input,respondentName:'changed'}));
 await c.draft(ids.task);
 await assert.rejects(c.submit(ids.task,input));await assert.rejects(c.save(ids.task,input));
 assert.equal(writes,1);assert.equal(keys,1);assert.equal(reads,2);
 assert.equal((await c.receipt(ids.task)).responseId,ids.response);assert.equal(lookups,1);
});

test('unknown hash does not fabricate a receipt if authorized lookup is refused',async()=>{
 let writes=0,lookups=0;
 const c=form.create(async(p,o)=>{if(p.endsWith('/receipt')){lookups++;throw Object.assign(Error('not found'),{status:404,code:'TASK_NOT_FOUND'});}if(!o)return initial('0');writes++;throw Object.assign(Error('unknown hash'),{status:409,code:'IDEMPOTENCY_VERSION_UNSUPPORTED'});},()=>ids.response);
 await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));
 await assert.rejects(c.receipt(ids.task));await assert.rejects(c.submit(ids.task,input));
 assert.equal(writes,1);assert.equal(lookups,1);
});


test('new client instance resumes all draft fields from the server without browser storage',async()=>{
 let stored=initial('0',null),writes=0;
 const api=async(p,o)=>{if(!o)return structuredClone(stored);writes++;stored=saved(String(BigInt(stored.revision)+1n),'MOTHER',JSON.parse(o.body));return structuredClone(stored);};
 const first=form.create(api,()=>ids.response);await first.draft(ids.task);await first.save(ids.task,{...input,respondentRelationship:'MOTHER'});
 const resumed=await form.create(api,()=>ids.response).draft(ids.task);
 assert.deepEqual(resumed.answers,input.answers);assert.equal(resumed.respondentRelationship,'MOTHER');assert.equal(resumed.respondentName,input.respondentName);assert.equal(resumed.filledOn,input.filledOn);assert.equal(resumed.revision,'1');assert.equal(writes,1);
});
test('duplicate draft saves send one PUT and keep its original revision',async()=>{
 let release,writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('4');writes++;assert.equal(JSON.parse(o.body).expectedRevision,'4');return new Promise(resolve=>release=resolve);},()=>ids.response);
 await c.draft(ids.task);const saving=c.save(ids.task,input);await assert.rejects(c.save(ids.task,input),/正在儲存/);assert.equal(writes,1);release(saved('5'));await saving;
});
test('malformed saved answers, fields and timestamp block future writes until explicit read',async()=>{
 for(const change of [r=>r.answers=[],r=>r.answers=[{questionId:'Q1',optionValue:'3'}],r=>r.answers=[{questionId:'Q1',optionValue:'0'},{questionId:'Q1',optionValue:'0'}],r=>r.respondentName='another',r=>r.filledOn='2026-10-23',r=>r.updatedAtUtc=null,r=>r.updatedAtUtc='invalid',r=>delete r.observation]){
  let writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');writes++;const result=saved('1');change(result);return result;},()=>ids.response);
  await c.draft(ids.task);await assert.rejects(c.save(ids.task,input),e=>e.draftReloadRequired===true);await assert.rejects(c.save(ids.task,input),/重新載入/);assert.equal(writes,1);
 }
});
test('draft read rejects malformed metadata and duplicate answers instead of rendering stale data',async()=>{
 for(const change of [r=>r.answers=[null],r=>r.answers=[{questionId:'Q1',optionValue:'0'},{questionId:'Q1',optionValue:'1'}],r=>r.respondentName=42,r=>r.updatedAtUtc='not a timestamp',r=>r.questionnaireVersionId='00000000-0000-0000-0000-000000000000']){
  const r=initial('2');change(r);const c=form.create(async()=>r,()=>ids.response);await assert.rejects(c.draft(ids.task));await assert.rejects(c.save(ids.task,input),/重新載入/);
 }
});
test('editing another questionnaire version cannot initiate a draft write',async()=>{
 let writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');writes++;return saved('1');},()=>ids.response);
 await c.draft(ids.task);await assert.rejects(c.save(ids.task,{...input,questionnaireVersionId:ids.response}),/版本/);assert.equal(writes,0);
});
test('caller mutation during save cannot change the saved-content comparison',async()=>{
 let release;const original=structuredClone(input);const c=form.create(async(p,o)=>!o?initial('0'):new Promise(resolve=>release=resolve),()=>ids.response);
 await c.draft(ids.task);const pending=c.save(ids.task,original);original.answers[0].optionValue='3';original.respondentRelationship='OTHER';release(saved('1'));assert.equal((await pending).revision,'1');
});
test('server trimming and answer order do not create false save failures',async()=>{
 const given={...input,respondentName:'  虛構家長  ',observation:'  note  ',answers:[{questionId:'Q2',optionValue:'1'},{questionId:'Q1',optionValue:'0'}]};
 const c=form.create(async(p,o)=>!o?initial('0'):saved('1','FATHER',{...given,respondentName:'虛構家長',observation:'note',answers:[...given.answers].reverse()}),()=>ids.response);
 await c.draft(ids.task);assert.equal((await c.save(ids.task,given)).revision,'1');
});


test('submit validates required name and calendar date before issuing a key or POST',async()=>{
 for(const changed of [{respondentName:''},{respondentName:' '},{filledOn:'invalid'},{filledOn:'2026-02-30'},{filledOn:'2026-13-01'},{filledOn:null},{observation:'x'.repeat(1001)}]){
  let writes=0,keys=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');writes++;return receipt;},()=>{keys++;return ids.response;});
  await c.draft(ids.task);await assert.rejects(c.submit(ids.task,{...input,...changed}));assert.equal(writes,0);assert.equal(keys,0);
 }
});
test('empty or malformed idempotency key never sends a submission',async()=>{
 for(const key of ['00000000-0000-0000-0000-000000000000','invalid',null]){
  let writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');writes++;return receipt;},()=>key);await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));assert.equal(writes,0);
 }
});
test('only complete UTC server receipts can confirm a submission',async()=>{
 for(const changed of [{responseId:'00000000-0000-0000-0000-000000000000'},{replayed:undefined},{replayed:'false'},{submittedAtUtc:42},{submittedAtUtc:'2026-10-22T00:00:00'},{submittedAtUtc:'2026-02-30T00:00:00Z'},{taskStatus:'IN_PROGRESS'}]){
  let writes=0;const c=form.create(async(p,o)=>{if(!o)return initial('0');writes++;return {...receipt,...changed};},()=>ids.response);await c.draft(ids.task);
  await assert.rejects(c.submit(ids.task,input),e=>e.submitOutcomeUnknown===true);await assert.rejects(c.save(ids.task,input),/提交結果/);assert.equal(writes,1);
 }
});
test('successful retry keeps the original serialized body and key after another draft read',async()=>{
 let writes=0,reads=0,keys=0,original;
 const c=form.create(async(p,o)=>{if(!o)return initial(++reads===1?'2':'99');writes++;if(writes===1){original={body:o.body,key:o.headers['Idempotency-Key']};throw Object.assign(new Error('lost'),{status:0});}
  assert.equal(o.body,original.body);assert.equal(o.headers['Idempotency-Key'],original.key);assert.equal(JSON.parse(o.body).expectedRevision,'2');return {...receipt,replayed:true};},()=>{keys++;return ids.response;});
 await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));await c.draft(ids.task);assert.equal((await c.submit(ids.task,input)).replayed,true);assert.equal(keys,1);assert.equal(writes,2);
});
test('receipt lookup is serialized with a pending submit, and an authorized receipt remains available',async()=>{
 let release,lookups=0;const c=form.create(async(p,o)=>{if(p.endsWith('/receipt')){lookups++;return receipt;}if(!o)return initial('0');return new Promise(resolve=>release=resolve);},()=>ids.response);
 await c.draft(ids.task);const saving=c.submit(ids.task,input);await assert.rejects(c.receipt(ids.task),/等待/);assert.equal(lookups,0);release(receipt);await saving;assert.equal((await c.receipt(ids.task,ids.version)).responseId,ids.response);assert.equal(lookups,1);
});
test('not-yet-existing receipt preserves pending submission and never bypasses 401 or 403',async()=>{
 let writes=0,keys=0;const c=form.create(async(p,o)=>{if(p.endsWith('/receipt'))throw Object.assign(Error('missing'),{status:404,code:'RESPONSE_NOT_FOUND'});if(!o)return initial('0');if(++writes===1)throw Object.assign(Error('lost'),{status:0});return {...receipt,replayed:true};},()=>{keys++;return ids.response;});
 await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));await assert.rejects(c.receipt(ids.task),e=>e.code==='RESPONSE_NOT_FOUND'&&!form.isAccessInvalidation(e));await c.submit(ids.task,input);assert.equal(keys,1);
 for(const status of [401,403])assert.equal(form.isAccessInvalidation({status,code:'RESPONSE_NOT_FOUND'}),true);
});
test('receipt for another questionnaire version cannot clear the pending intent',async()=>{
 let writes=0,keys=0;const c=form.create(async(p,o)=>{if(p.endsWith('/receipt'))return {...receipt,questionnaireVersionId:ids.response};if(!o)return initial('0');if(++writes===1)throw Object.assign(Error('lost'),{status:0});return receipt;},()=>{keys++;return ids.response;});
 await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));await assert.rejects(c.receipt(ids.task,ids.version),/回執/);await c.submit(ids.task,input);assert.equal(keys,1);
});
test('definitive draft conflict requires an explicit new read before a new submission intent',async()=>{
 let writes=0,keys=0;const c=form.create(async(p,o)=>{if(!o)return initial(writes?'2':'1');writes++;if(writes===1)throw Object.assign(Error('stale'),{status:409,code:'DRAFT_CONFLICT'});assert.equal(JSON.parse(o.body).expectedRevision,'2');return receipt;},()=>++keys===1?ids.response:ids.consent);
 await c.draft(ids.task);await assert.rejects(c.submit(ids.task,input));await assert.rejects(c.submit(ids.task,input),/重新載入/);assert.equal(writes,1);await c.draft(ids.task);await c.submit(ids.task,input);assert.equal(writes,2);assert.equal(keys,2);
});
