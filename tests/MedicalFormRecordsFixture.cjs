'use strict';
const fs=require('node:fs/promises'),path=require('node:path'),base=require('./MedicalFinalWiringFixture.cjs');
const origin=base.origin;
// Isolated consumer fixture: uses only synthetic DTOs, never a backend or database.
async function setup(browser,viewport,permissions=base.all,options={}){
 const x=await base.setup(browser,viewport,permissions),{page,tasks}=x;
 if(options.mixed){
  tasks[0].questionnaireTitle=options.long?'兒童發展與日常生活觀察問卷'.repeat(12):'SNAP-IV 評量表';
  tasks[0].createdAtUtc='2026-11-28T23:30:00Z';
  tasks[1].questionnaireTitle='SNAP-IV 評量表';tasks[1].submittedAtUtc='2026-11-30T23:30:00Z';
  tasks.push({...tasks[0],taskId:'50000000-0000-4000-8000-000000000011',questionnaireTitle:'克氏行為量表',respondentRole:'TEACHER',taskStatus:'IN_PROGRESS'},
   {...tasks[2],taskId:'50000000-0000-4000-8000-000000000012',questionnaireTitle:'已取消觀察問卷',taskStatus:'CANCELLED',submittedAtUtc:null,isRequired:false,cancelledAtUtc:'2026-12-01T01:00:00Z',cancelledByUserId:'30000000-0000-4000-8000-000000000001',cancellationReason:'合成取消紀錄'});
 }
 if(options.empty)tasks.splice(0);
 if(options.role)await page.route('**/api/auth/me',r=>r.fulfill({status:200,contentType:'application/json',body:JSON.stringify({userId:'30000000-0000-4000-8000-000000000001',username:'隔離人員',role:options.role,permissions})}));
 await page.route('**/export.xlsx',r=>{x.calls.push({p:new URL(r.request().url()).pathname,method:'GET'});return r.fulfill({status:200,headers:{'Content-Type':'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet','Content-Disposition':'attachment; filename="synthetic.xlsx"'},body:Buffer.from([80,75,3,4,0,0,0,0])});});
 x.goRecords=()=>x.go('case-detail.html?source=api&caseId='+x.id+'&tab=forms');return x;
}
module.exports={setup,origin,all:base.all};
