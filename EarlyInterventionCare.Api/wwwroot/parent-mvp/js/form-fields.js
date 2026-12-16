/* Typed form fields. Answers retain the shared questionId + optionValue contract. */
(function(root){
 'use strict';
 const esc=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
 const types=new Set(['singleChoice','multiChoice','text','textarea','date','number']);
 function valid(q){return q&&typeof q.questionId==='string'&&q.questionId.trim()&&typeof q.text==='string'&&q.text.trim()&&types.has(q.type)&&
  (q.options===undefined&&!q.type.endsWith('Choice')||Array.isArray(q.options)&&(!q.type.endsWith('Choice')||q.options.length>0)&&q.options.every(o=>o&&typeof o.value==='string'&&typeof o.label==='string')&&new Set(q.options.map(o=>o.value)).size===q.options.length)&&
  (!['text','textarea'].includes(q.type)||Number.isInteger(q.maxLength)&&q.maxLength>0&&q.maxLength<=1000)&&
  (q.type!=='number'||Number.isFinite(q.min)&&Number.isFinite(q.max)&&q.min<=q.max);}
 const required=q=>q.requiredOnSubmit??q.required;
 function enabled(q,values){if(!q.enableWhen)return true;const w=q.enableWhen;return (w.values||[w.value]).includes(values[w.questionId]);}
 function validAnswer(q,value){
  if(typeof value!=='string')return false;
  if(q.type==='singleChoice')return q.options.some(o=>o.value===value);
  if(q.type==='multiChoice'){try{const a=JSON.parse(value);return Array.isArray(a)&&a.length>0&&new Set(a).size===a.length&&a.every(v=>q.options.some(o=>o.value===v));}catch{return false;}}
  if(q.type==='number')return /^(?:\d+(?:\.\d*)?|\.\d+)$/.test(value)&&Number(value)>=q.min&&Number(value)<=q.max;
  if(q.type==='date'){const d=new Date(value+'T00:00:00Z');return /^\d{4}-\d{2}-\d{2}$/.test(value)&&Number.isFinite(d.getTime())&&d.toISOString().slice(0,10)===value;}
  return !!value.trim()&&value.length<=q.maxLength&&!Array.from(value).some(c=>c.charCodeAt(0)<32&&!(q.type==='textarea'&&'\n\r\t'.includes(c)));
 }
 function render(questions,answers=[]){const values=new Map(answers.map(a=>[a.questionId,a.optionValue]));let previous='';
  return questions.map((q,i)=>{if(!valid(q))throw new Error('表單定義格式有誤。');const v=values.get(q.questionId)||'',name='field-'+i;
   if(v&&!validAnswer(q,v))throw new Error('已保存的答案不符合表單版本。');
   let section='';if(q.section&&q.section!==previous){previous=q.section;section=`<h2 class="form-section">${esc(q.section)}</h2>`;}
   let field;
   if(q.type.endsWith('Choice')){const selected=q.type==='multiChoice'&&v?JSON.parse(v):[v];field='<div class="field-options">'+q.options.map(o=>`<label><input type="${q.type==='multiChoice'?'checkbox':'radio'}" name="${name}" value="${esc(o.value)}" ${selected.includes(o.value)?'checked':''}><span>${esc(o.label)}</span></label>`).join('')+'</div>';}
   else if(q.type==='textarea')field=`<textarea name="${name}" aria-label="${esc(q.text)}" maxlength="${q.maxLength}" rows="3">${esc(v)}</textarea>`;
   else field=`<input name="${name}" aria-label="${esc(q.text)}" type="${q.type==='number'?'number':q.type==='date'?'date':'text'}" ${q.type==='number'?`min="${q.min}" max="${q.max}" step="any"`:`maxlength="${q.maxLength||10}"`} value="${esc(v)}">`;
   return section+`<fieldset data-field="${i}"><legend>${esc(q.order)}. ${esc(q.text)} <small>${required(q)?'必填':'選填'}</small></legend>${field}</fieldset>`;
  }).join('');}
 function raw(container,questions){const values={};questions.forEach((q,i)=>{const fields=Array.from(container.querySelectorAll(`[name="field-${i}"]`));
  if(q.type.endsWith('Choice')){const a=fields.filter(x=>x.checked).map(x=>x.value);if(a.length)values[q.questionId]=q.type==='multiChoice'?JSON.stringify(a):a[0];}
  else if(fields[0]?.value.trim())values[q.questionId]=fields[0].value.trim();});return values;}
 function read(container,questions){const values=raw(container,questions);return questions.filter(q=>enabled(q,values)&&values[q.questionId]!==undefined).map(q=>({questionId:q.questionId,optionValue:values[q.questionId]}));}
 function sync(container,questions){const values=raw(container,questions);questions.forEach((q,i)=>{const box=container.querySelector(`[data-field="${i}"]`),active=enabled(q,values);box.hidden=!active;
  box.querySelectorAll('input,textarea').forEach(e=>{e.disabled=!active;e.required=active&&required(q)&&q.type!=='multiChoice';e.setCustomValidity('');});
  if(active&&required(q)&&q.type==='multiChoice'&&!values[q.questionId])box.querySelector('input')?.setCustomValidity('請至少選擇一個選項。');});}
 const api={valid,validAnswer,enabled,render,read,sync};if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.EarlyCareFormFields=api;
})(typeof window==='undefined'?globalThis:window);
