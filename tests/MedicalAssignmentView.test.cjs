'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),view=require('../EarlyInterventionCare.Api/wwwroot/js/medical-assignment-view.js');
test('assignment presentation uses Directory names, formal type and specialty only',()=>{
 const row=view.person({displayName:'王測試',professionalType:'DOCTOR',specialty:'兒童發展'});assert.equal(row.avatar,'王');assert.equal(row.name,'王測試');assert.equal(row.description,'醫師 · 兒童發展');
 assert.equal(view.person({displayName:'林測試',professionalType:'THERAPIST',specialty:'語言治療師'}).description,'治療師 · 語言治療師');
});
test('unavailable personnel never turn UUIDs into names or invent titles',()=>{
 assert.deepEqual(view.person(null),{name:'未提供',avatar:'—',title:'職稱未提供',specialty:'專業類別未提供',description:'職稱未提供 · 專業類別未提供',type:null});
 assert.equal(view.person({displayName:' ',professionalType:'OTHER',specialty:''}).type,null);
});
test('counts use the full current set; incomplete classification stays unknown, zero stays zero',()=>{
 const current=[{evaluatorUserId:'one'},{evaluatorUserId:'off-page'}],directory=new Map([['one',{professionalType:'DOCTOR'}],['off-page',{professionalType:'THERAPIST'}]]);
 assert.deepEqual(view.stats(current,directory),{total:2,doctors:1,therapists:1});directory.delete('off-page');assert.deepEqual(view.stats(current,directory),{total:2,doctors:null,therapists:null});assert.deepEqual(view.stats([],directory),{total:0,doctors:0,therapists:0});
});
test('operation acknowledgements distinguish adding, replacing and revoking',()=>{assert.match(view.success('add'),/新增/);assert.match(view.success('replace'),/已更新/);assert.match(view.success('revoke'),/已解除/);});
