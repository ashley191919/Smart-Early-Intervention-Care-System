(function(root,factory){const value=factory();if(typeof module==='object'&&module.exports)module.exports=value;else root.MedicalAssignmentView=value;})(typeof window==='object'?window:globalThis,function(){
 'use strict';
 const titles=Object.freeze({DOCTOR:'醫師',THERAPIST:'治療師'}),text=value=>typeof value==='string'&&value.trim()?value.trim():null;
 function person(metadata){
  const name=text(metadata?.displayName),type=Object.hasOwn(titles,metadata?.professionalType)?metadata.professionalType:null,specialty=text(metadata?.specialty),title=type?titles[type]:null;
  return {name:name||'未提供',avatar:name?Array.from(name)[0]:'—',title:title||'職稱未提供',specialty:specialty||'專業類別未提供',description:[...new Set([title||'職稱未提供',specialty||'專業類別未提供'])].join(' · '),type};
 }
 // AssignmentSet.current is the complete authorized set; candidate pages are never a denominator.
 function stats(current,directory){const people=current.map(row=>person(directory.get(row.evaluatorUserId))),known=people.every(row=>row.type);return {total:current.length,doctors:known?people.filter(row=>row.type==='DOCTOR').length:null,therapists:known?people.filter(row=>row.type==='THERAPIST').length:null};}
 const success=action=>({add:'新增評估人員分配成功。',replace:'評估人員分配已更新。',revoke:'已解除評估人員分配。'})[action]||'評估人員分配已更新。';
 return Object.freeze({person,stats,success});
});
