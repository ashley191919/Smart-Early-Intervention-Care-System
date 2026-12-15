"use strict";
const {test}=require('node:test');
const assert=require('node:assert/strict');
const api=require('../EarlyInterventionCare.Api/wwwroot/js/medical-api.js');
const model=require('../EarlyInterventionCare.Api/wwwroot/js/medical-case-model.js');
const {record}=require('./MedicalBasicTabFixture.cjs').create();
const cases=[
 ['backend partial mask','A*******89','A*******89'],
 ['all stars','**********','**********'],
 ['short all stars','******','******'],
 ['null',null,'未提供'],['omitted',undefined,'未提供'],
 ['empty','','未提供'],['whitespace','   ','未提供'],['missing label','未提供','未提供'],
 ['full synthetic ID','A123456789','A12*******'],
 ['legacy mask','A12*******','A12*******'],
 ['invalid length','A******89','已遮罩'],['excess visible digits','A******789','已遮罩'],
 ['lowercase prefix','a*******89','已遮罩'],['invalid prefix','1*******89','已遮罩'],
 ['unmasked suffix','A*******8X','已遮罩'],['embedded markup','<b>A*******89</b>','已遮罩'],
 ['padded partial',' A*******89 ','已遮罩']
];
for(const [label,input,expected] of cases)test('ordinary national ID: '+label,()=>{
 const dto={...record,nationalId:input};
 assert.ok(api.caseDto(dto).nationalId===expected,'safe DTO output');
 assert.ok(model.toViewModel(dto).nationalId===expected,'safe detail/list view model output');
 assert.ok(api.caseDto(api.caseDto(dto)).nationalId===expected,'idempotent DTO output');
});
test('other field masking remains unchanged',()=>{
 const source={...record,nationalId:'A*******89'},before={...source,nationalId:null};
 const a=api.caseDto(source),b=api.caseDto(before);delete a.nationalId;delete b.nationalId;
 assert.ok(JSON.stringify(a)===JSON.stringify(b),'national ID does not change other fields');
 assert.ok(a.childName!==source.childName,'child name stays masked');
});
