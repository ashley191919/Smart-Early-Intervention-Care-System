const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');const vm=require('node:vm');const path=require('node:path');
const ids={task:'11111111-1111-4111-8111-111111111111',version:'22222222-2222-4222-8222-222222222222',other:'33333333-3333-4333-8333-333333333333'};
const definition=id=>({taskId:id,questionnaireVersionId:id===ids.task?ids.version:ids.other,title:'測試問卷',versionNumber:'1',instructions:'說明',questions:[{questionId:'Q1',order:1,text:'題目',requiredOnSubmit:true,options:[{value:'0',label:'沒有'},{value:'1',label:'有'}]}]});
const empty=(id=ids.task)=>({taskId:id,questionnaireVersionId:id===ids.task?ids.version:ids.other,revision:'0',respondentName:null,filledOn:null,respondentRelationship:null,answers:[],observation:null,updatedAtUtc:null,taskStatus:'PENDING'});
const decode=s=>s.replace(/&quot;/g,'"').replace(/&#39;/g,"'").replace(/&lt;/g,'<').replace(/&gt;/g,'>').replace(/&amp;/g,'&');
// Minimal DOM double for the real UI event handlers; not a browser/layout measurement.
class Node {
 constructor(){this.listeners={};this.value='';this.textContent='';this.hidden=false;this.disabled=false;}
 addEventListener(type,fn){(this.listeners[type]??=[]).push(fn);}
 async emit(type,event={}){for(const fn of this.listeners[type]??[])await fn(event);}
 focus(){this.focused=true;} reportValidity(){return true;}
}
class Body extends Node {
 set innerHTML(html){this.html=html;this.form=null;this.status=new Node();this.error=new Node();this.error.hidden=true;this.buttons={};
  this.heading=new Node();if(!html.includes('parent-answer-form')){if(html.includes('data-form-refresh-status')){const button=new Node();button.hidden=true;button.hasAttribute=key=>key==='data-form-refresh-status';this.buttons['refresh-status']=button;}return;}
  const form=this.form=new Node();form.elements={};
  for(const name of ['respondentName','filledOn']){const n=new Node();n.value=decode(html.match(new RegExp(`name="${name}" value="([^"]*)"`))?.[1]??'');form.elements[name]=n;}
  form.elements.relationship=new Node();form.elements.relationship.value=html.match(/<option value="([A-Z_]+)" selected>/)?.[1]??'';
  form.elements.observation=new Node();form.elements.observation.value=decode(html.match(/<textarea[^>]*>([\s\S]*?)<\/textarea>/)?.[1]??'');
  form.answers={};for(const match of html.matchAll(/name="answer-(\d+)" value="([^"]*)" checked/g))form.answers[match[1]]=decode(match[2]);
  form.querySelector=selector=>{const answer=selector.match(/answer-(\d+)/);return answer?(form.answers[answer[1]]===undefined?null:{value:form.answers[answer[1]]}):selector==='.parent-form-status'?this.status:selector==='.parent-form-error'?this.error:null;};
  for(const name of ['save','submit','reload','receipt']){const button=new Node();button.hasAttribute=key=>key==='data-form-'+name;this.buttons[name]=button;}
 }
 querySelector(selector){if(selector==='h3')return this.heading;if(selector==='[data-form-refresh-status]')return this.buttons['refresh-status'];return selector==='form'?this.form:selector==='.parent-form-status'?this.status:selector==='.parent-form-error'?this.error:null;}
}
async function fixture({fail=null,saved=null,definitionLoader=null,submitFailure=null,reloadResult=true}={}){
 const body=new Body(),title=new Node(),modal=new Node();modal.open=false;modal.classList={add(){}};
 modal.querySelector=selector=>selector==='[data-form-submit]'?body.buttons.submit:selector==='#modal-body'?body:selector==='#modal-title'?title:['form','.parent-answer-form'].includes(selector)?body.form:null;
 modal.querySelectorAll=selector=>selector.startsWith('.parent-answer-form')?Object.values(body.form?.elements??{}):Object.values(body.buttons);
 modal.showModal=()=>modal.open=true;modal.close=()=>modal.open=false;
 let stored=saved??empty(),gets=0,puts=0,release=null,delay=false,lastInput=null,accessError=null,submits=0,lookups=0,reloads=0,receipt=null,reloadValue=reloadResult,keys=[];
 const api=async(p,o)=>{if(p.endsWith('/receipt')){lookups++;if(!receipt)throw Object.assign(new Error('not yet'),{status:404,code:'RESPONSE_NOT_FOUND'});return receipt;}if(o&&p.endsWith('/submit')){submits++;lastInput=JSON.parse(o.body);keys.push(o.headers['Idempotency-Key']);if(delay)await new Promise(resolve=>release=resolve);if(submitFailure&&submits===1)throw Object.assign(new Error('lost'),submitFailure);receipt={responseId:ids.other,taskId:p.split('/')[4],questionnaireVersionId:lastInput.questionnaireVersionId,taskStatus:'SUBMITTED',replayed:submits>1,submittedAtUtc:'2026-11-29T00:00:00Z'};return receipt;}if(!o){gets++;return structuredClone({...stored,taskId:p.split('/')[4]});}puts++;lastInput=JSON.parse(o.body);
  if(delay)await new Promise(resolve=>release=resolve);
  if(fail)throw Object.assign(new Error('synthetic failure'),fail);
  stored={...lastInput,taskId:p.split('/')[4],revision:String(BigInt(stored.revision)+1n),taskStatus:'IN_PROGRESS',updatedAtUtc:'2026-11-29T00:00:00Z'};return structuredClone(stored);};
 const window={EarlyCareParentClient:{loadDefinition:definitionLoader??(async(api,id)=>definition(id))}};
 const sandbox={window,crypto:{randomUUID:()=>ids.other},localStorage:{getItem(){throw Error('No local draft fallback');},setItem(){throw Error('No local draft fallback');}}};
 for(const name of ['parent-questionnaire-client.js','parent-questionnaire-ui.js'])vm.runInNewContext(fs.readFileSync(path.join(__dirname,'../EarlyInterventionCare.Api/wwwroot/js',name),'utf8'),sandbox);
 let ui;ui=window.EarlyCareParentFormUI.create({api,modal,closeDialog:async()=>{if(ui)ui.invalidate();modal.close();return true;},reload:async()=>{reloads++;return reloadValue;},onAccessError:e=>{accessError=e;}});
 async function click(name){await modal.emit('click',{target:{closest:selector=>selector==='[data-form-'+name+']'?body.buttons[name]:null}});await new Promise(resolve=>setImmediate(resolve));}
 async function edit(name,value){body.form.elements[name].value=value;await body.form.emit('input');}
 return {ui,modal,body,click,edit,api,async submit(){await body.form.emit('submit',{preventDefault(){}});await new Promise(resolve=>setImmediate(resolve));},get submits(){return submits;},get lookups(){return lookups;},get reloads(){return reloads;},get keys(){return keys;},set reloadResult(value){reloadValue=value;},get gets(){return gets;},get puts(){return puts;},get accessError(){return accessError;},get lastInput(){return lastInput;},set delay(value){delay=value;},finish(){release();}};
}
test('saved draft renders original relationship and answers; empty draft leaves relationship unselected',async()=>{
 const f=await fixture();await f.ui.open(ids.task);assert.equal(f.body.form.elements.relationship.value,'');assert.equal(f.ui.isDirty(),false);
 const existing={...empty(),revision:'4',respondentName:'虛構家長',filledOn:'2026-11-29',respondentRelationship:'GRANDPARENT',answers:[{questionId:'Q1',optionValue:'1'}],updatedAtUtc:'2026-11-29T00:00:00Z',taskStatus:'IN_PROGRESS'};
 const resumed=await fixture({saved:existing});await resumed.ui.open(ids.task);assert.equal(resumed.body.form.elements.relationship.value,'GRANDPARENT');assert.equal(resumed.body.form.answers[0],'1');assert.equal(resumed.ui.isDirty(),false);
});
test('editing marks unsaved changes and confirmed save makes the form clean',async()=>{
 const f=await fixture();await f.ui.open(ids.task);await f.edit('respondentName','虛構家長');assert.equal(f.ui.isDirty(),true);assert.equal(f.body.status.textContent,'尚有變更未儲存');await f.click('save');assert.equal(f.puts,1);assert.equal(f.ui.isDirty(),false);assert.match(f.body.status.textContent,/草稿已保存/);
});
test('in-flight save locks inputs, prevents duplicate PUT, and remains dirty until confirmed',async()=>{
 const f=await fixture();await f.ui.open(ids.task);await f.edit('respondentName','未存');f.delay=true;await f.click('save');assert.equal(f.ui.isBusy(),true);assert.equal(f.body.form.elements.respondentName.disabled,true);assert.equal(f.ui.isDirty(),true);await f.click('save');assert.equal(f.puts,1);f.finish();await new Promise(resolve=>setImmediate(resolve));assert.equal(f.ui.isBusy(),false);assert.equal(f.ui.isDirty(),false);
});
test('network uncertainty keeps typed values and blocks saves until an explicit confirmed reload',async()=>{
 const f=await fixture({fail:{status:0}});await f.ui.open(ids.task);await f.edit('respondentName','保留輸入');await f.click('save');assert.equal(f.body.form.elements.respondentName.value,'保留輸入');assert.equal(f.body.buttons.save.disabled,true);assert.equal(f.body.buttons.reload.disabled,false);assert.equal(f.ui.isDirty(),true);await f.click('save');assert.equal(f.puts,1);
 await f.click('reload');assert.equal(f.gets,1);assert.equal(f.body.form.elements.respondentName.value,'保留輸入');await f.click('reload');assert.equal(f.gets,2);assert.equal(f.body.form.elements.respondentName.value,'');assert.equal(f.ui.isDirty(),false);
});
test('409 keeps input, and edits cancel an earlier reload confirmation',async()=>{
 const f=await fixture({fail:{status:409,code:'DRAFT_CONFLICT'}});await f.ui.open(ids.task);await f.edit('respondentName','第一版');await f.click('save');await f.click('reload');await f.edit('respondentName','再次修改');await f.click('reload');assert.equal(f.gets,1);assert.equal(f.body.form.elements.respondentName.value,'再次修改');assert.match(f.body.error.textContent,/取代目前尚未儲存/);await f.click('reload');assert.equal(f.gets,2);
});
test('access invalidation invokes the privacy cleanup callback instead of retrying',async()=>{
 const f=await fixture({fail:{status:403,code:'CONSENT_REQUIRED'}});await f.ui.open(ids.task);await f.edit('respondentName','家長');await f.click('save');assert.equal(f.puts,1);assert.equal(f.accessError.code,'CONSENT_REQUIRED');assert.equal(f.ui.isBusy(),false);
});
test('late definition of an old task cannot replace the new task draft/version',async()=>{
 let resolveOld;const f=await fixture({definitionLoader:async(api,id)=>id===ids.task?new Promise(resolve=>resolveOld=resolve):definition(id),saved:empty(ids.other)});
 const old=f.ui.open(ids.task);await new Promise(resolve=>setImmediate(resolve));await f.ui.open(ids.other);resolveOld(definition(ids.task));await old;await f.edit('respondentName','新任務');await f.click('save');assert.equal(f.lastInput.questionnaireVersionId,ids.other);assert.equal(f.puts,1);
});

async function complete(f){await f.edit('respondentName','虛構家長');await f.edit('filledOn','2026-10-22');await f.edit('relationship','MOTHER');f.body.form.answers[0]='0';}
test('confirmed submit shows the receipt and refreshes server state once',async()=>{
 const f=await fixture();await f.ui.open(ids.task);await complete(f);await f.submit();assert.equal(f.submits,1);assert.match(f.body.html,/問卷已提交/);assert.match(f.body.html,/回執編號/);assert.equal(f.reloads,1);assert.equal(f.ui.isDirty(),false);
});
test('unknown submit locks inputs and retries the original key without automatic POST',async()=>{
 const f=await fixture({submitFailure:{status:0}});await f.ui.open(ids.task);await complete(f);await f.submit();assert.equal(f.submits,1);assert.equal(f.body.form.elements.respondentName.disabled,true);assert.equal(f.body.buttons.submit.textContent,'重試原提交');assert.equal(f.body.buttons.save.disabled,true);assert.equal(f.body.buttons.reload.disabled,true);await f.submit();assert.equal(f.submits,2);assert.equal(f.keys[0],f.keys[1]);assert.match(f.body.html,/問卷已提交/);
});
test('confirmed receipt survives a failed list refresh and retries only the refresh',async()=>{
 const f=await fixture({reloadResult:false});await f.ui.open(ids.task);await complete(f);await f.submit();assert.match(f.body.html,/問卷已提交/);assert.match(f.body.error.textContent,/提交回執已確認/);assert.equal(f.body.buttons['refresh-status'].hidden,false);assert.equal(f.submits,1);f.reloadResult=true;await f.click('refresh-status');assert.equal(f.reloads,2);assert.equal(f.submits,1);assert.equal(f.body.buttons['refresh-status'].hidden,true);assert.equal(f.body.error.hidden,true);
});
test('missing receipt leaves editable answers in place and does not invoke access cleanup',async()=>{
 const f=await fixture();await f.ui.open(ids.task);await complete(f);await f.click('receipt');assert.equal(f.lookups,1);assert.equal(f.accessError,null);assert.equal(f.body.form.elements.respondentName.value,'虛構家長');assert.match(f.body.error.textContent,/尚未查到/);
});
