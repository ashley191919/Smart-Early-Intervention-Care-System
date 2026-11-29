'use strict';
const {test,before,after}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {createContext}=require('../EarlyInterventionCare.Api/wwwroot/js/medical-demo-capabilities.js');
const {createFixture}=require('./MedicalRoleFixtures.cjs');
const {createRolePreviewServer,isApi}=require('./MedicalRolePreviewServer.cjs');
const root=path.join(__dirname,'../EarlyInterventionCare.Api/wwwroot');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');
const context=(key='manager',extra={})=>createContext({isolated:true,mode:'demo',...createFixture(key),...extra});
const keys=['doctor-a','doctor-b','therapist-a','therapist-b'];
const writes=['case.edit','contact.create','appointment.write','todo.write','assignment.manage'];
const pending=['dashboard','case.status','questionnaire.assign','tracking.notify','unknown.permission'];
test('manager lists all 24 same-hospital fixtures; foreign hospital excluded',()=>{
 const f=createFixture();f.cases.push({...f.cases[0],id:'FOREIGN',organizationId:'OTHER'});
 const c=context('manager',f);assert.equal(c.list().length,24);assert.equal(c.owns('FOREIGN'),false);assert.equal(c.owns('MISSING'),false);
});
for(const key of keys)test(key+' lists only active assignments and has a distinct set',()=>{
 const f=createFixture(key),c=context(key);const expected=f.cases.filter(row=>f.assignments[row.id].includes(f.actor.id)).map(row=>row.id);
 assert.deepEqual(c.list().map(row=>row.id),expected);assert.ok(expected.length>0&&expected.length<24);
 for(const row of f.cases)assert.equal(c.can('case.read',row.id),expected.includes(row.id));
});
test('four evaluators have different stable identity and assignment sets',()=>{
 assert.equal(new Set(keys.map(k=>context(k).actor.id)).size,4);assert.equal(new Set(keys.map(k=>context(k).list().map(r=>r.id).join(','))).size,4);
});
for(const key of keys)test(key+' cannot directly execute writes or inspect tracking/other evaluators',()=>{
 const c=context(key);const id=c.list()[0].id;let changes=0;
 for(const capability of writes){assert.equal(c.can(capability,id),false);assert.throws(()=>c.run(capability,id,()=>changes++),/DEMO_CAPABILITY_DENIED/);}
 assert.throws(()=>c.run('case.create',null,()=>changes++),/DEMO_CAPABILITY_DENIED/);
 for(const cap of ['tracking.read','assignment.read'])assert.equal(c.can(cap,id),false);assert.equal(changes,0);
});
test('manager can execute existing memory editor operations; pending powers denied',()=>{
 const c=context();for(const cap of writes)assert.equal(c.run(cap,'DEMO-001',()=>7),7);assert.equal(c.can('case.create'),true);
 for(const cap of pending)assert.equal(c.can(cap,'DEMO-001'),false);
});
for(const key of ['manager',...keys])test(key+' may read assigned questionnaire progress/results but cannot invent download availability',()=>{
 const c=context(key),id=c.list()[0].id;for(const cap of ['questionnaire.progress','questionnaire.result','questionnaire.download'])assert.equal(c.can(cap,id),true);
 assert.match(read('response-detail.html'),/button[^>]*disabled[^>]*>匯出 Excel/);
 for(const cap of pending)assert.equal(c.can(cap,id),false);
});
for(const role of ['ADMIN','PARENT','TEACHER','DOCTOR','THERAPIST','UNKNOWN',null])test('unknown/unapproved role denied: '+role,()=>{
 const f=createFixture();f.actor.role=role;const c=context('manager',f);assert.equal(c.can('case.list'),false);assert.deepEqual(c.list(),[]);
 assert.throws(()=>c.run('case.create',null,()=>assert.fail()),/DENIED/);
});
for(const state of [{active:false},{organizationId:'FOREIGN'},{id:''}])test('invalid/current-inactive actor rejected '+JSON.stringify(state),()=>{
 const f=createFixture();Object.assign(f.actor,state);const c=context('manager',f);assert.deepEqual(c.list(),[]);assert.equal(c.can('case.create'),false);
});
test('unqualified evaluator cannot read assigned cases',()=>{
 const f=createFixture('doctor-a');f.actor.qualified=false;assert.deepEqual(context('doctor-a',f).list(),[]);
});
test('missing organization cannot accidentally authorize undefined equality',()=>{
 const f=createFixture();delete f.organizationId;delete f.actor.organizationId;assert.equal(context('manager',f).can('case.create'),false);
});
for(const mode of ['api','unknown',null])test('non-demo context never grants UI capability: '+mode,()=>{
 const c=context('manager',{mode});assert.equal(c.active,false);assert.equal(c.can('case.create'),false);assert.deepEqual(c.list(),[]);
});
test('a role or URL alone cannot activate the capability model',()=>{
 assert.equal(createContext({...createFixture(),mode:'demo'}).active,false);
 const code=read('js/medical-demo-role-ui.js');let called=0;
 vm.runInNewContext(code,{document:{getElementById:()=>null},window:{MedicalDemoCapabilities:{createContext(){called++;}}},location:{search:'?previewActor=manager'}});
 assert.equal(called,0);
});
for(const search of ['?source=api','?source=invalid','?source=api&source=medical-demo','?caseId=11111111-1111-4111-8111-111111111111'])test('browser adapter rejects API/source ambiguity '+search,()=>{
 const f={...createFixture(),isolation:'medical-role-preview-v1'};let called=0;
 vm.runInNewContext(read('js/medical-demo-role-ui.js'),{URLSearchParams,document:{getElementById:()=>({textContent:JSON.stringify(f)})},window:{MedicalDemoCapabilities:{createContext(){called++;throw Error('must not create');}}},location:{search,pathname:'/response-detail.html'}});
 assert.equal(called,0);
});
test('assignment changes are memory-only; revocation immediately removes membership in the shared context',()=>{
 const manager=context(),doctor=createFixture('doctor-a');assert.equal(manager.assignmentData().initialByCase['DEMO-001'].includes(doctor.actor.id),true);
 manager.replaceAssignments('DEMO-001',[]);assert.deepEqual(manager.assignmentData().initialByCase['DEMO-001'],[]);
 assert.throws(()=>manager.replaceAssignments('DEMO-001',['A','A']),/INVALID/);
 assert.ok(context().assignmentData().initialByCase['DEMO-001'].includes(doctor.actor.id));
 const updated=context('doctor-a',{assignments:manager.assignmentData().initialByCase});assert.equal(updated.owns('DEMO-001'),false);
 assert.throws(()=>updated.replaceAssignments('DEMO-001',[]),/DENIED/);
});
test('returned actor, case rows and assignment copies cannot mutate trusted context',()=>{
 const c=context('doctor-a');const row=c.list()[0];row.id='FORGED';const copy=context().assignmentData();copy.initialByCase['DEMO-002'].push(c.actor.id);
 assert.throws(()=>c.assignmentData(),/DENIED/);
 assert.equal(c.owns('DEMO-002'),false);assert.equal(c.list()[0].id,'DEMO-001');assert.throws(()=>{c.actor.role='CASE_MANAGER';},TypeError);
});
test('direct assignment write rejects evaluators outside the shared fixture directory',()=>{
 assert.throws(()=>context().replaceAssignments('DEMO-001',['FOREIGN-PERSON']),/INVALID_DEMO_ASSIGNMENTS/);
});
// Execute the actual entry functions/callback bodies under denial, without DOM capture handlers.
// A missed guard reaches missing editor state and fails; no test-only callback is substituted.
function body(source,marker){const start=source.indexOf(marker);assert.ok(start>=0,marker);let i=source.indexOf('{',start),depth=1,j=i+1;while(depth&&j<source.length){if(source[j]==='{')depth++;if(source[j]==='}')depth--;j++;}assert.equal(depth,0);return source.slice(i+1,j-1);}
const deniedWindow={MedicalDemoAccess:{active:true,caseId:'DEMO-001',can:()=>false}};
for(const marker of ['function openContactModal()','function createContactRecord()','function openAppointmentModal(','function openTaskModal(','function openConfirmation('])test('direct legacy function denies before touching record state: '+marker,()=>{
 vm.runInNewContext('(function(){'+body(read('js/case-detail.js'),marker)+'})()', {window:deniedWindow,canContact:()=>false,canAppointment:()=>false});
});
for(const file of ['case-create','case-edit','case-detail'])test('direct submit callback denies before validation or mutation: '+file,()=>{
 let prevented=false;vm.runInNewContext('(function(event){'+body(read('js/'+file+'.js'),'form.addEventListener("submit", (event) =>')+'})(event)',
 {window:deniedWindow,canContact:()=>false,event:{preventDefault(){prevented=true;}}});assert.equal(prevented,true);
});
test('actual appointment and todo submit callbacks contain independent capability checks',()=>{
 const source=read('js/case-detail.js');const chunks=source.split('form.addEventListener("submit", (event) =>').slice(1);assert.equal(chunks.length,3);
 for(const chunk of chunks){let prevented=false;const code=body('MARK'+chunk,'MARK');vm.runInNewContext('(function(event){'+code+'})(event)',{window:deniedWindow,canContact:()=>false,canAppointment:()=>false,event:{preventDefault(){prevented=true;}}});assert.equal(prevented,true);}
});
test('runtime forbids direct SharedDemo writes and filters result lookup by case',async()=>{
 const task=JSON.parse(fs.readFileSync(path.join(root,'../Development/MedicalDemoFixture.json'),'utf8'));
 const window={MedicalDemoAccess:{...context('doctor-b'),detailHref:()=>null}};
 vm.runInNewContext(fs.readFileSync(path.join(__dirname,'MedicalRolePreviewRuntime.js'),'utf8'),{window,document:{getElementById:()=>({textContent:JSON.stringify([task])})},URLSearchParams});
 for(const method of ['assign','grant','revoke','save','reset'])assert.throws(()=>window.SharedDemo[method](),/DENIED/);
 assert.equal(window.SharedDemo.tasks().length,0);
 assert.equal(await window.MedicalDemo.resolve([],new URLSearchParams({taskId:task.id,caseId:task.caseId,source:'medical-demo'}).toString()),null);
});
test('new UI and runtime contain no persistence writes or API calls',()=>{
 for(const file of ['js/medical-demo-capabilities.js','js/medical-demo-role-ui.js'])assert.doesNotMatch(read(file),/localStorage|sessionStorage|\bfetch\s*\(/);
 assert.doesNotMatch(fs.readFileSync(path.join(__dirname,'MedicalRolePreviewRuntime.js'),'utf8'),/localStorage|sessionStorage|\bfetch\s*\(/);
});
let server,origin;
before(async()=>{server=createRolePreviewServer();await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));origin='http://127.0.0.1:'+server.address().port;});
after(()=>new Promise(resolve=>{server.closeAllConnections();server.close(resolve);}));
for(const key of ['manager',...keys,'unknown'])test('isolated HTTP document injects only explicit fixture '+key,async()=>{
 const html=await(await fetch(origin+'/cases.html?previewActor='+key)).text();assert.match(html,/medical-role-fixture/);assert.match(html,/medical-demo-capabilities/);assert.doesNotMatch(html,/src=["'][^"']*shared-demo\.js/);
 const payload=JSON.parse(html.match(/id="medical-role-fixture">([^<]+)</)[1]);assert.equal(payload.key,key);assert.equal(payload.actor.role,createFixture(key).actor.role);
});
test('API-mode document has no role injection and auth identity is unchanged',async()=>{
 const html=await(await fetch(origin+'/cases.html?source=api&previewActor=doctor-a')).text();assert.doesNotMatch(html,/medical-role-fixture|medical-demo-role-ui/);
 const response=await fetch(origin+'/api/auth/me',{headers:{Referer:origin+'/cases.html?source=api&previewActor=doctor-a'}});assert.equal((await response.json()).role,'CASE_MANAGER');
 assert.equal(isApi(new URL(origin+'/case-detail.html?source=api')),true);
});
test('Dashboard and every restricted direct page also receive the denial adapter',async()=>{
 for(const page of ['staff-dashboard','case-create','case-edit','form-assign','case-detail','case-detail-empty','response-detail']){
  const html=await(await fetch(origin+'/'+page+'.html?previewActor=doctor-a')).text();
  assert.match(html,/id="medical-role-fixture"/);assert.match(html,/medical-demo-role-ui/);
 }
});
test('changing the preview case cannot borrow the other detail template child',async()=>{
 const direct=await(await fetch(origin+'/case-detail.html?previewActor=doctor-a&previewCase=DEMO-001')).text();
 const alternate=await(await fetch(origin+'/case-detail-empty.html?previewActor=doctor-a&previewCase=DEMO-001')).text();
 const main=s=>s.split('<main')[1].split('</main>')[0];assert.equal(main(direct),main(alternate));
});
test('existing login page is byte-identical, without a role selector or injected fixture',async()=>{
 const html=await(await fetch(origin+'/staff-login.html?previewActor=manager')).text();assert.equal(html,read('staff-login.html'));assert.doesNotMatch(html,/medical-role-fixture/);
});
test('product pages do not activate the preview module or expose role switching',()=>{
 for(const page of ['staff-login','staff-dashboard','cases','case-create','case-detail','case-detail-empty','case-edit','response-detail'])assert.doesNotMatch(read(page+'.html'),/medical-role-fixture|medical-demo-capabilities|previewActor/);
});
test('unknown or duplicate preview selector is fail-closed',async()=>{
 const html=await(await fetch(origin+'/cases.html?previewActor=manager&previewActor=doctor-a')).text();const payload=JSON.parse(html.match(/id="medical-role-fixture">([^<]+)</)[1]);assert.equal(payload.actor.role,'UNKNOWN');
});
