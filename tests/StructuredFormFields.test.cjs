'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const fields=require('../EarlyInterventionCare.Api/wwwroot/parent-mvp/js/form-fields.js');
const root=path.resolve(__dirname,'../EarlyInterventionCare.Api/wwwroot/forms');
const load=code=>JSON.parse(fs.readFileSync(path.join(root,code.toLowerCase()+'.json'),'utf8'));
for(const [code,count,role] of [['SNAP_IV',26,'PARENT'],['CLANCY',14,'PARENT'],['FJUH_INTAKE',141,'PARENT'],['FJUH_SATISFACTION',38,'PARENT'],['FJUH_SCHOOL',63,'TEACHER']])test(code+' preserves a role-specific version and all field identities',()=>{
 const f=load(code);assert.equal(f.questions.length,count);assert.equal(f.respondentRole,role);assert.equal(f.schemaVersion,'forms-v2');
 assert.equal(new Set(f.questions.map(q=>q.questionId)).size,count);assert(f.questions.every(fields.valid));assert.match(f.sourceSha256,/^[a-f0-9]{64}$/);
});
test('school keeps original three scopes, 60 frequency questions and three separate comments',()=>{const f=load('FJUH_SCHOOL');
 assert.deepEqual([...new Set(f.questions.map(q=>q.section))],['範疇一','範疇二','範疇三']);
 assert.equal(f.questions.filter(q=>q.type==='textarea').length,3);
 assert.deepEqual(f.questions.filter(q=>q.type==='singleChoice').map(q=>q.sourceCell).filter(Boolean).length,60);
 assert.deepEqual(f.questions[0].options.map(o=>o.value),['1','2','3','4','5']);
});
test('satisfaction therapy questions depend on the original treatment choice',()=>{const f=load('FJUH_SATISFACTION'),conditional=f.questions.filter(q=>q.enableWhen);
 assert.equal(conditional.length,14);const gate=conditional[0].enableWhen.questionId;
 for(const q of conditional){assert.equal(fields.enabled(q,{[gate]:'2'}),false);assert.equal(fields.enabled(q,{[gate]:'1'}),true);assert.equal(fields.enabled(q,{}),false);}
});
test('single choice, multiple choice, number and date reject malformed values',()=>{const f=load('FJUH_INTAKE');
 const multi=f.questions.find(q=>q.type==='multiChoice'),number=f.questions.find(q=>q.type==='number'),date=f.questions.find(q=>q.type==='date');
 assert(fields.validAnswer(multi,'["1","2"]'));for(const v of ['["1","1"]','["FORGED"]','{}','[]'])assert(!fields.validAnswer(multi,v));
 for(const v of ['-1','Infinity','1e3','abc'])assert(!fields.validAnswer(number,v));assert(fields.validAnswer(number,'2.5'));
 assert(!fields.validAnswer(date,'2026-02-30'));assert(fields.validAnswer(date,'2024-02-29'));
});
test('saved text is rendered as text and cannot inject markup or attribute handlers',()=>{const q=load('FJUH_INTAKE').questions.find(q=>q.type==='text');
 const value='<img src=x onerror="alert(1)">';const html=fields.render([q],[{questionId:q.questionId,optionValue:value}]);
 assert(!html.includes('<img'));assert(html.includes('&lt;img'));assert(html.includes('&quot;'));
});
test('unknown types and unknown selected values fail closed',()=>{const q=load('FJUH_INTAKE').questions[0];assert(!fields.valid({...q,type:'html'}));
 const school=load('FJUH_SCHOOL').questions[0];assert.throws(()=>fields.render([school],[{questionId:school.questionId,optionValue:'99'}]));
});

for(const code of ['snap_iv_teacher_technical','clancy_teacher_technical','fjuh_intake_teacher_technical','fjuh_satisfaction_teacher_technical','fjuh_school_parent_technical'])test(code+' opens and restores text answers without choice options',()=>{
 const definition=load(code);assert(definition.questions.every(fields.valid));
 const q={questionId:'omitted-options',text:'文字觀察',type:'textarea',required:true,maxLength:400};
 const value='合成觀察\n第二行 <測試>';assert(fields.validAnswer(q,value));
 assert.doesNotThrow(()=>fields.render(definition.questions));
 const html=fields.render([q],[{questionId:q.questionId,optionValue:value}]);
 assert(html.includes('<textarea'));assert(html.includes('合成觀察\n第二行 &lt;測試&gt;'));
 const container={querySelectorAll(){return [{value}];}};
 assert.deepEqual(fields.read(container,[q]),[{questionId:q.questionId,optionValue:value}]);
 assert(!fields.validAnswer(q,'x'.repeat(q.maxLength+1)));
});

for(const [source,other,count] of [['snap_iv','snap_iv_teacher_technical',26],['clancy','clancy_teacher_technical',14],['fjuh_intake','fjuh_intake_teacher_technical',141],['fjuh_satisfaction','fjuh_satisfaction_teacher_technical',38],['fjuh_school','fjuh_school_parent_technical',63]])test(source+' has identical full content and field layout across roles',()=>{
 const a=load(source),b=load(other);assert.notEqual(a.respondentRole,b.respondentRole);
 assert.equal(b.versionNumber,'dual-role-full-v1');assert.equal(b.questions.length,count);
 assert.deepEqual(b.questions,a.questions);assert.equal(b.instructions,a.instructions);assert.equal(b.title,a.title);
 assert.equal(fields.render(b.questions),fields.render(a.questions));
 const catalog=JSON.parse(fs.readFileSync(path.join(root,'catalog.json'),'utf8'));
 const item=catalog.find(x=>x.file===other+'.json');assert.equal(item.questionCount,count);assert.equal(item.version,b.versionNumber);
});

test('choice options remain required and malformed supplied options are rejected',()=>{
 const base={questionId:'q',text:'問題',maxLength:400};
 for(const type of ['singleChoice','multiChoice'])for(const options of [undefined,null,[],{},[{value:'x',label:'X'},{value:'x',label:'Y'}],[{value:'x'}]])assert(!fields.valid({...base,type,options}));
 for(const type of ['text','textarea','date','number']){
  const q={...base,type,min:0,max:10};assert(fields.valid(q));assert(fields.valid({...q,options:[]}));
  for(const options of [null,{},[{value:'x'}]])assert(!fields.valid({...q,options}));
 }
});
