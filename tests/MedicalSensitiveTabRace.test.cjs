"use strict";
// Deferred transport and JSON gates: deterministic, synthetic, no network or logging of raw fields.
const {test}=require('node:test'),assert=require('node:assert/strict'),view=require('../EarlyInterventionCare.Api/wwwroot/js/medical-sensitive-view.js');
const deferred=()=>{let resolve,reject;const promise=new Promise((a,b)=>{resolve=a;reject=b;});return {promise,resolve,reject};};
const ids=['detail-national-id','detail-address','detail-phone','detail-email'];
const masks=['A*******89','新北市********','0912******','s***@example.invalid'];
function setup(){
 const doc=new EventTarget(),win=new EventTarget();doc.defaultView=win;const nodes={},requests=[];
 for(const [i,id]of ids.entries()){
  const attrs=new Map(),events=new Map(),button={disabled:false,title:'',setAttribute:(k,v)=>attrs.set(k,v),getAttribute:k=>attrs.get(k),addEventListener:(k,f)=>events.set(k,f),removeEventListener:k=>events.delete(k),click:()=>events.get('click')()};
  const field={textContent:masks[i],parentElement:{querySelector:()=>button,parentElement:{querySelector:()=>({textContent:'synthetic field'})}}};nodes[id]={field,button};
 }
 const controller=view.attach({ownerDocument:doc,querySelector:s=>nodes[s.slice(1)]?.field},{caseId:'case-synthetic',guardianId:'guardian-synthetic',getContext:()=>({role:'CASE_MANAGER',permissions:['case.read','case.update','case.sensitive.read']}),cookieFetch:()=>{const gate=deferred();requests.push(gate);return gate.promise;}});
 const body=(tag)=>({caseId:'case-synthetic',nationalId:'synthetic-id-'+tag,address:'synthetic-address-'+tag,primaryContact:{guardianId:'guardian-synthetic',phone:'synthetic-phone-'+tag,email:'synthetic-email-'+tag}});
 const response=(tag)=>({ok:true,headers:{get:()=> 'application/json'},json:async()=>body(tag)});
 return {nodes,requests,controller,body,response};
}
for(const id of ids){
 test('stale transport failure cannot enable or overwrite a newer pending request: '+id,async()=>{
  const x=setup(),{field,button}=x.nodes[id],old=button.click();x.controller.clear();const fresh=button.click();x.requests[0].reject({status:503});await old;assert.ok(button.disabled&&field.textContent==='查詢中…');x.requests[1].resolve(x.response('new'));await fresh;assert.ok(button.getAttribute('aria-pressed')==='true'&&!button.disabled);x.controller.clear();assert.ok(field.textContent===masks[ids.indexOf(id)]);x.controller.dispose();
 });
 test('stale transport success cannot replace a completed newer request: '+id,async()=>{
  const x=setup(),{field,button}=x.nodes[id],old=button.click();x.controller.clear();const fresh=button.click();x.requests[1].resolve(x.response('new'));await fresh;const expected=field.textContent;x.requests[0].resolve(x.response('old'));await old;assert.ok(field.textContent===expected&&button.getAttribute('aria-pressed')==='true'&&!button.disabled);x.controller.dispose();
 });
 test('stale JSON completion cannot replace newer disclosure: '+id,async()=>{
  const x=setup(),{field,button}=x.nodes[id],json=deferred(),started=deferred(),old=button.click();x.requests[0].resolve({ok:true,headers:{get:()=> 'application/json'},json:()=>{started.resolve();return json.promise;}});await started.promise;x.controller.clear();const fresh=button.click();x.requests[1].resolve(x.response('new'));await fresh;const expected=field.textContent;json.resolve(x.body('old'));await old;assert.ok(field.textContent===expected&&button.getAttribute('aria-pressed')==='true');x.controller.dispose();
 });
 test('stale JSON rejection cannot paint an error or clear newer disclosure: '+id,async()=>{
  const x=setup(),{field,button}=x.nodes[id],json=deferred(),started=deferred(),old=button.click();x.requests[0].resolve({ok:true,headers:{get:()=> 'application/json'},json:()=>{started.resolve();return json.promise;}});await started.promise;x.controller.clear();const fresh=button.click();x.requests[1].resolve(x.response('new'));await fresh;const expected=field.textContent;json.reject(Error('synthetic parse failure'));await old;assert.ok(field.textContent===expected&&button.getAttribute('aria-pressed')==='true');x.controller.dispose();
 });
}
