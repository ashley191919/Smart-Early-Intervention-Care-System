'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const source=fs.readFileSync(path.join(__dirname,'../EarlyInterventionCare.Api/wwwroot/parent-mvp/js/parent-entry-consent.js'),'utf8');
function setup(targets,scopeCode='CASE'){
 const dialogs=[],writes=[];
 const element=()=>({listeners:{},setAttribute(){},addEventListener(name,fn){this.listeners[name]=fn;},after(){},focus(){}});
 const document={body:{append(){}},createElement(tag){
  const e=element();if(tag!=='dialog')return e;
  const nodes=new Map();e.querySelector=selector=>{
   if(!nodes.has(selector))nodes.set(selector,element());return nodes.get(selector);
  };
  e.querySelector('form').elements={dataUse:element(),teacher:element()};
  e.querySelector('form').querySelector=e.querySelector;
  e.showModal=()=>{e.open=true;dialogs.push(e);};
  e.close=()=>{e.open=false;};e.remove=()=>{};return e;
 }};
 const window={addEventListener(){},EarlyCareParentConsentClient:{create:()=>({load:async()=>({document:{scopeCode,content:'同意正文'},targets})})}};
 vm.runInNewContext(source,{window,document,crypto:{randomUUID:()=> 'request'}});
 return {dialogs,ensure:options=>window.EarlyCareParentEntryConsent.ensure(async(...args)=>writes.push(args),options),writes};
}
const target=caseId=>({caseId,consentId:'consent-'+caseId,dataUseDecision:'AGREED',teacherParticipation:'DECLINED'});
const tick=()=>new Promise(resolve=>setImmediate(resolve));
test('review opens only the selected child and close does not open another dialog',async()=>{
 const h=setup([target('first'),target('selected'),target('third')]);
 const pending=h.ensure({review:true,caseId:'selected'});await tick();
 assert.equal(h.dialogs.length,1);
 const modal=h.dialogs[0];modal.querySelector('[data-exit]').listeners.click();await pending;
 assert.equal(modal.open,false);assert.equal(h.dialogs.length,1);assert.equal(h.writes.length,0);
});
test('teacher participation update uses only the selected child consent',async()=>{
 const h=setup([target('first'),target('selected')]);
 const pending=h.ensure({review:true,caseId:'selected'});await tick();
 const modal=h.dialogs[0],form=modal.querySelector('form');
 form.elements.teacher.checked=true;form.elements.teacher.listeners.change();
 await form.listeners.submit({preventDefault(){}});await pending;
 assert.equal(h.writes[0][0],'/api/parent/cases/selected/teacher-participation');
 assert.equal(JSON.parse(h.writes[0][1].body).consentId,'consent-selected');
 assert.equal(h.dialogs.length,1);
});
test('missing or stale selected child never falls back to another child',async()=>{
 for(const caseId of [undefined,'missing']){
  const h=setup([target('first')]);await assert.rejects(h.ensure({review:true,caseId}),/目前孩子/);
  assert.equal(h.dialogs.length,0);
 }
});
test('initial entry still checks all required consents independently of selection',async()=>{
 const h=setup([target('first'),{...target('second'),dataUseDecision:'DECLINED'}]);
 await assert.rejects(h.ensure({caseId:'first'}),{code:'CONSENT_REQUIRED'});
});
test('account-scoped review keeps its existing close behavior',async()=>{
 const h=setup([target(null)],'ACCOUNT');
 const pending=h.ensure({review:true,caseId:'selected'});await tick();
 h.dialogs[0].querySelector('[data-exit]').listeners.click();await pending;
 assert.equal(h.dialogs.length,1);
});
