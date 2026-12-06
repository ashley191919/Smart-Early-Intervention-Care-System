"use strict";
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
test('binding controller defaults inert and production pages never load the candidate wiring',()=>{
 const controller=require('../EarlyInterventionCare.Api/wwwroot/js/medical-parent-binding-controller.js');
 assert.equal(typeof controller.attach({ownerDocument:{}}).dispose,'function');
 for(const page of ['case-detail.html','case-detail-empty.html'])assert.doesNotMatch(fs.readFileSync(path.join(__dirname,'../EarlyInterventionCare.Api/wwwroot',page),'utf8'),/medical-parent-binding-(api|controller)/);
});
