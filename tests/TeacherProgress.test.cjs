const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const progress=require('../EarlyInterventionCare.Api/wwwroot/js/teacher-progress.js');
const definition=require('../EarlyInterventionCare.Api/wwwroot/forms/clancy_teacher_technical.json');
const form={id:'task',taskId:'task',versionId:'version',definition};
const body=(n=7)=>({taskId:'task',questionnaireVersionId:'version',taskStatus:'IN_PROGRESS',updatedAtUtc:'2026-12-17T02:00:00Z',answers:definition.questions.slice(0,n).map(q=>({questionId:q.questionId,optionValue:q.options[0].value}))});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
test('saved answers update from seven to nine of fourteen',async()=>{
 assert.equal(definition.questions.length,14);
 for(const n of [0,7,9,14]){
  const saved=await progress.load(form,async path=>{assert.equal(path,'/tasks/task/draft');return response(body(n));});
  assert.equal(Object.keys(saved.answers).length,n);assert.ok(saved.savedAt);assert.equal(saved.submittedAt,null);
 }
});
test('new empty draft has no saved timestamp',async()=>{
 const data=body(0);data.updatedAtUtc=null;data.taskStatus='PENDING';
 assert.equal((await progress.load(form,async()=>response(data))).savedAt,null);
});
test('reject mismatched, duplicate, unknown and invalid answers',async()=>{
 for(const mutate of [d=>d.taskId='other',d=>d.questionnaireVersionId='other',d=>d.answers.push(d.answers[0]),d=>d.answers[0].questionId='unknown',d=>d.answers[0].optionValue='invalid',d=>d.updatedAtUtc='invalid']){
  const d=body();mutate(d);await assert.rejects(progress.load(form,async()=>response(d)));
 }
});
test('failed requests never become empty progress',async()=>{
 for(const status of [401,403,404,500])await assert.rejects(progress.load(form,async()=>response({},status)));
});
test('submitted state needs a matching receipt',async()=>{
 const receipt={taskId:'task',questionnaireVersionId:'version',taskStatus:'SUBMITTED',submittedAtUtc:'2026-12-17T03:00:00Z'};
 const load=()=>progress.load(form,async path=>path.endsWith('/draft')?response({},409):response(receipt));
 assert.ok((await load()).submittedAt);receipt.taskId='other';await assert.rejects(load());
});
test('conditional hidden answers are excluded',async()=>{
 const q={questionId:'a',text:'A',type:'singleChoice',options:[{value:'no',label:'No'}]};
 const f={...form,definition:{questions:[q,{...q,questionId:'b',enableWhen:{questionId:'a',value:'yes'}}]}};
 const d={...body(0),answers:[{questionId:'a',optionValue:'no'},{questionId:'b',optionValue:'no'}]};
 assert.equal(Object.keys((await progress.load(f,async()=>response(d))).answers).length,1);
});
const source=fs.readFileSync(require.resolve('../EarlyInterventionCare.Api/wwwroot/js/teacher-workspace.js'),'utf8');
test('home renders saved question count, percent and continue button',()=>{
 const nodes={};const context={$:id=>nodes[id]??=( {} ),forms:[{id:'task',title:'問卷',desc:'14題',questions:Array(14),color:''}],draft:()=>({savedAt:1,answers:{}}),count:()=>7,completed:()=>0,authorizedMode:true,sharedMode:false,icon:()=>'',escapeText:String,formatter:new Intl.DateTimeFormat(),Intl,Date};
 vm.runInNewContext(source.slice(source.indexOf('function renderHome()'),source.indexOf('function renderQuestionnaireList()')),context);
 vm.runInNewContext('renderHome()',context);
 assert.match(nodes['task-list'].innerHTML,/已填題數 7 \/ 14/);assert.match(nodes['task-list'].innerHTML,/50%/);assert.match(nodes['task-list'].innerHTML,/繼續填寫/);
});
test('late response cannot overwrite a newer refresh',async()=>{
 let resolve;let calls=0;
 const context={authorizedMode:true,assignedTask:{},forms:[form],state:{forms:{}},TeacherProgress:{load:()=>++calls===1?new Promise(r=>resolve=r):Promise.resolve({savedAt:2,answers:{0:'new'}})},teacherApiBase:'',fetch(){},draft:()=>({}),renderHome(){},renderQuestionnaireList(){},$:()=>({hidden:true})};
 vm.createContext(context);
 vm.runInContext(source.slice(source.indexOf('let progressSequence='),source.indexOf("window.addEventListener('pagehide'")),context);
 const first=vm.runInContext('refreshStructuredProgress()',context);await vm.runInContext('refreshStructuredProgress()',context);resolve({savedAt:1,answers:{}});await first;
 assert.equal(context.state.forms.task.savedAt,2);
});
