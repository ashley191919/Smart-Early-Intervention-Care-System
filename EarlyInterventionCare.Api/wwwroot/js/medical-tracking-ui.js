(function(root,factory){const value=factory();if(typeof module==='object'&&module.exports)module.exports=value;else root.MedicalTrackingUi=value;})(typeof window==='object'?window:globalThis,function(){
 'use strict';
 const date=value=>value?value.replaceAll('-','/'):'未提供';
 const timestamp=value=>new Date(value).toLocaleString('zh-TW',{timeZone:'Asia/Taipei',hour12:false});
 function node(doc,tag,text,cls){const e=doc.createElement(tag);if(text!==undefined)e.textContent=text;if(cls)e.className=cls;return e;}
 function fields(doc,rows,cls){const dl=node(doc,'dl',undefined,cls);for(const [label,value]of rows){const group=node(doc,'div'),dd=node(doc,'dd');group.append(node(doc,'dt',label));if(typeof value==='string')dd.textContent=value;else dd.append(value);group.append(dd);dl.append(group);}return dl;}
 function pager(parent,{label,size=20,load}){
  const doc=parent.ownerDocument,footer=node(doc,'div',undefined,'tracking-pagination'),message=node(doc,'p'),nav=node(doc,'nav'),current=node(doc,'span','1','tracking-page-current');nav.setAttribute('aria-label',label+'分頁');current.setAttribute('aria-current','page');message.setAttribute('role','status');
  const button=(text,aria,fn)=>{const b=node(doc,'button',text,'tracking-page-button');b.type='button';b.setAttribute('aria-label',aria);b.addEventListener('click',fn);return b;};
  let page=1;
  const previous=button('‹','上一頁'+label,()=>load(page-1)),next=button('›','下一頁'+label,()=>load(page+1)),retry=button('重試','重試讀取'+label,()=>load(page));
  nav.append(previous,current,next);footer.append(message,nav,retry);parent.append(footer);
  return {update(state,{totalCount,count=state.rows.length}={}){
   page=state.page;const ready=['ready','empty'].includes(state.phase),busy=state.phase==='loading'||state.writePhase==='saving';
   current.textContent=String(page);current.setAttribute('aria-label','第 '+page+' 頁');
   message.textContent=state.phase==='error'?state.message:state.phase==='loading'?'正在載入'+label+'…':totalCount===undefined?'第 '+page+' 頁，本頁 '+count+' 筆':'共 '+totalCount+' 筆';
   previous.disabled=busy||!ready||page<=1;next.disabled=busy||!ready||page>=100000||(totalCount===undefined?count<size:page*size>=totalCount);retry.hidden=state.phase!=='error';nav.hidden=state.phase==='error';
   footer.hidden=ready&&page===1&&(totalCount===undefined?count<size:totalCount<=size);
  },dispose(){footer.remove();}};
 }
 return Object.freeze({node,fields,date,timestamp,pager});
});
