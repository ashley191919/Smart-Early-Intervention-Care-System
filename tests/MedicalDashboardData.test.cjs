'use strict';const {test}=require('node:test'),assert=require('node:assert/strict'),api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-dashboard-data.js'),f=require('./MedicalDashboardFixture.cjs');
test('Dashboard six states retain four categories with FORM_COMPLETED still in progress',()=>{assert.deepEqual(api.states.map(api.category),['pending-contact','pending-contact','in-progress','in-progress','in-progress','completed']);assert.equal(api.filters.length,4);});
test('Dashboard full-scope aggregate is independent of reminder page size',()=>{const x=api.adaptSummary(f.summary());assert.deepEqual([x.total,x.pendingContact,x.inProgress,x.completed],[6,2,3,1]);});
test('Dashboard rejects missing states, partial counts and inconsistent totals',()=>{for(const x of [{...f.summary(),total:7},{...f.summary(),byStatus:{NEW:1}},{...f.summary(),total:-1}])assert.throws(()=>api.adaptSummary(x));});
test('Dashboard refuses mixed snapshots and unmatched filters',()=>{const s=api.adaptSummary(f.summary());assert.throws(()=>api.adaptReminders({...f.reminders(),snapshotId:'other'},s,'all'));assert.throws(()=>api.adaptReminders(f.reminders(),s,'completed'));});
test('Dashboard priority only sorts, completed filter uses update time then stable ID',()=>{const rows=f.reminders().items;rows[1].casePriority='HIGH';assert.equal(api.sort(rows)[0].casePriority,'HIGH');assert.equal(api.sort(rows,'completed')[0].reminderId,[...rows].sort((a,b)=>a.reminderId.localeCompare(b.reminderId))[0].reminderId);assert.equal(rows.length,6);});
test('Dashboard ports disabled by default; no invented endpoint or Case-list counting',async()=>{let calls=0;await assert.rejects(api.createClient({summaryReader:()=>calls++}).read(),{status:403});assert.equal(calls,0);});
test('Dashboard passes filter, numbered page and server snapshot to injected feed reader',async()=>{let args;const c=api.createClient({enabled:true,summaryReader:async()=>f.summary(),reminderReader:async x=>{args=x;return f.reminders(x.filter);}});assert.equal((await c.read('in-progress',1,'opaque+/=')).reminders.items.length,3);assert.deepEqual(args,{filter:'in-progress',page:1,pageSize:10,snapshotToken:'opaque+/=',snapshotId:'mock-snapshot-1'});});
test('Dashboard supports one atomic snapshot reader without a second aggregate request',async()=>{let calls=0;const c=api.createClient({enabled:true,snapshotReader:async q=>{calls++;return {summary:f.summary(),reminders:f.reminders(q.filter)};}});assert.equal((await c.read('completed')).reminders.totalCount,1);assert.equal(calls,1);});
test('Dashboard empty reminders retain independently supplied whole-scope statistics',()=>{const summary=api.adaptSummary(f.summary()),feed=api.adaptReminders({...f.reminders(),items:[],totalCount:0,totalPages:0},summary,'all');assert.equal(feed.items.length,0);assert.equal(summary.total,6);});
test('Confirmed tracking updates notify once; failed writes never notify or invalidate known data as success',async()=>{const core=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-operation-core.js'),ids=require('./MedicalTestIds.cjs');let saved=0,fail=false;const row={caseId:ids.id};const c={list:async()=>[row],id:r=>r.caseId,mutate:async()=>{if(fail)throw new core.OperationError(403);}};const store=core.createStore({client:c,getContext:()=>({caseId:ids.id,role:'CASE_MANAGER',sessionKey:'trusted-test-session',permissions:['read','write']}),readPermission:'read',writePermission:'write',onSaved:x=>{assert.equal(x.caseId,ids.id);saved++;}});await store.load();await Promise.all([store.mutate('update',ids.id),store.mutate('update',ids.id)]);assert.equal(saved,1);fail=true;await store.mutate('update',ids.id);assert.equal(saved,1);assert.equal(store.snapshot().phase,'error');});

test('official atomic reader uses Cookie owner, scoped query and opaque encoded snapshot',async()=>{
 let call;const reader=api.createSnapshotReader({cookieFetch:async(...args)=>{call=args;return Response.json({summary:f.summary(),reminders:f.reminders()});}});
 await reader({filter:'all',page:2,pageSize:10,snapshotToken:'opaque+/='});const url=new URL(call[0],'https://isolated.invalid');
 assert.equal(url.pathname,'/api/medical/dashboard');assert.equal(url.searchParams.get('snapshot'),'opaque+/=');assert.equal(url.searchParams.get('pageSize'),'10');assert.equal(call[1].cache,'no-store');assert.equal(call[1].redirect,'error');
});
test('official reader preserves cursor-expiry code, HTTP failures and never retries',async()=>{
 for(const status of [401,403,409,503]){let calls=0;const reader=api.createSnapshotReader({cookieFetch:async()=>{calls++;return Response.json({code:'CURSOR_EXPIRED',message:'SECRET'},{status});}});
 await assert.rejects(reader({filter:'all',page:2,pageSize:10,snapshotToken:'opaque'}),e=>e.status===status&&e.code==='CURSOR_EXPIRED'&&!e.message.includes('SECRET'));assert.equal(calls,1);}
});
test('official reminder contract accepts only neutral priority and enabled sources',()=>{
 const summary=api.adaptSummary(f.summary());for(const patch of [{casePriority:'HIGH'},{kind:'CONTACT'},{kind:'OTHER'}]){
 const data=f.reminders();Object.assign(data.items[0],patch);assert.throws(()=>api.adaptReminders(data,summary,'all'));}
 const data=f.reminders();data.generatedAtUtc='2026-12-07T00:00:00Z';assert.throws(()=>api.adaptReminders(data,summary,'all'));
});

test('dashboard opaque snapshot reaches shared transport while encoded path traversal remains blocked',async()=>{
 const medical=require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');let seen;
 const transport=medical.createTransport({origin:'https://dashboard.invalid',fetchImpl:async(p,o)=>{seen={p,o};return Response.json({});}});
 const path='/api/medical/dashboard?filter=all&page=2&pageSize=10&snapshot=opaque%2B%2F%3D';await transport.fetch(path);
 assert.equal(seen.p,path);assert.equal(seen.o.credentials,'same-origin');assert.equal(seen.o.redirect,'error');
 for(const p of ['/api/%2e%2e/medical/dashboard?cursor=a%2Fb','/api/medical/dashboard#evil','https://other.invalid/api/medical/dashboard'])assert.throws(()=>transport.resolve(p));
});
for(const totalCount of [0,1,10,11,22])test('numbered Dashboard envelope preserves server total '+totalCount,()=>{
 const source=f.reminders(),last=Math.max(1,Math.ceil(totalCount/10));for(let page=1;page<=last;page++){
  const items=Array.from({length:Math.min(10,Math.max(0,totalCount-(page-1)*10))},(_,i)=>({...source.items[0],reminderId:'synthetic-'+((page-1)*10+i)}));
  const value={...source,page,pageSize:10,totalCount,totalPages:Math.ceil(totalCount/10),items};const result=api.adaptReminders(value,api.adaptSummary(f.summary()),'all');assert.equal(result.totalCount,totalCount);assert.equal(result.page,page);assert.equal(result.items.length,items.length);
 }
});
test('Dashboard never accepts a mismatched page size or invented page envelope',async()=>{
 let calls=0;const reader=api.createSnapshotReader({cookieFetch:async()=>{calls++;return Response.json({});}});
 for(const input of [{page:0},{pageSize:20},{page:100001},{snapshotToken:''}])await assert.rejects(reader({filter:'all',...input}),{status:400});assert.equal(calls,0);
 const summary=api.adaptSummary(f.summary()),source=f.reminders();for(const patch of [{pageSize:20},{totalPages:99},{page:0},{snapshotToken:null},{items:[]},{page:undefined}])assert.throws(()=>api.adaptReminders({...source,...patch},summary,'all'));
});
