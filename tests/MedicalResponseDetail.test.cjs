'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),r=require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-result.js');
const value={caseId:'20000000-0000-4000-8000-000000000001',taskId:'40000000-0000-4000-8000-000000000001',responseId:'80000000-0000-4000-8000-000000000001',questionnaireVersionId:'60000000-0000-4000-8000-000000000001'};
const snapshot={title:'歷史問卷',questions:[{questionId:'zero',text:'零值',type:'number'},{questionId:'empty',text:'未回答',type:'text'},{questionId:'multi',text:'複選',type:'multiChoice',options:[{value:'b',label:'乙'},{value:'a',label:'甲'}]},{questionId:'conditional',text:'條件題',type:'text',enableWhen:{questionId:'zero',value:'1'}}]};
const project=answers=>r.definition({...value,definitionSnapshot:snapshot},{...value,answers});
test('answer counts distinguish zero, absent, empty text, empty multi and inactive questions',()=>{
 const d=project([{questionId:'zero',optionValue:'0'},{questionId:'empty',optionValue:''},{questionId:'multi',optionValue:'[]'}]);
 assert.deepEqual(d.questions.map(q=>q.answered),[true,false,false,false]);assert.equal(d.questions[0].answer,'0');assert.equal(d.questions[3].answer,'不適用（條件未符合）');assert.equal(d.version,null);
});
test('multiple selections retain submitted ordering and historical labels; long raw text stays complete',()=>{
 const d=project([{questionId:'multi',optionValue:'["a","b"]'},{questionId:'empty',optionValue:'<script>\n長答案'.repeat(200)}]);
 assert.equal(d.questions[2].answer,'甲、乙');assert.equal(d.questions[1].answer,'<script>\n長答案'.repeat(200));assert.deepEqual(d.questions.map(q=>q.questionId),snapshot.questions.map(q=>q.questionId));
});
