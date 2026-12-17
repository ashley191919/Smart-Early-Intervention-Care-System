'use strict';
// Test-owned fixtures. The production Host and browser pages never import this file.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const { records } = require('./MedicalCaseFixtures.cjs');
const form = Object.freeze({ childName: '測試幼兒', gender: 'male', birthDate: '2021-05-12',
  nationalId: 'A123456789', address: '', contactName: '測試家長', relationship: 'mother', phone: '0912000000', email: '' });
const actor = Object.freeze({ userId: '10000000-0000-4000-8000-000000000001', username: 'synthetic_staff',
  role: 'CASE_MANAGER', permissions: ['case.read'] });
const caseId = records[0].caseId;
const detail = Object.freeze({ ...records[0], primaryContact: {
  guardianId: '20000000-0000-4000-8000-000000000001', isPrimaryContact: true, linkStatus: 'ACTIVE', revision: 0,
  displayName: '測試家長', relationship: 'MOTHER', phone: '0912000000', email: 'test@example.invalid' } });
async function staffHarness({ failure, csrfFailure, pendingPost, createdBody = { ...detail, caseStatus: 'NEW', revision: 0, address: null }, postStatus = 201,
  detailBody = detail, detailFailure, session = actor, prefix = '', location } = {}) {
  const calls = [], redirects = [];
  const protectedArea = { hidden: true, replaceChildren() {} };
  const window = { MedicalApiConfig: { apiBaseUrl: prefix }, addEventListener() {},
    location: { origin: 'https://localhost:7127', search: '?source=api', replace: value => redirects.push(value) } };
  const context = { window, Headers, URL, AbortController, DOMException, setTimeout, clearTimeout,
    CustomEvent: class { constructor(type, options) { this.type = type; this.detail = options?.detail; } },
    document: { querySelectorAll: () => [protectedArea], querySelector: () => null, dispatchEvent() {} },
    fetch: async (url, options = {}) => {
      calls.push({ url, options });
      const route = url.slice(prefix.length);
      let status = 200, body;
      if (route === '/api/auth/me') { status = session ? 200 : 401; body = session || {}; }
      else if (route === '/api/auth/csrf') { status = csrfFailure || 200; body = { requestToken: 'synthetic-csrf' }; }
      else if (route === '/api/cases' && options.method === 'POST') {
        if (pendingPost) await pendingPost;
        if (failure === 'network') throw new Error('synthetic network failure');
        status = failure || postStatus; body = failure ? { code: status === 403 ? 'CSRF_VALIDATION_FAILED' : status === 409 ? 'CONTACT_ALREADY_EXISTS' : 'SYNTHETIC_FAILURE', message: '<untrusted server detail>' } : createdBody;
      } else if (route === '/api/cases/' + caseId) { status = detailFailure || 200; body = detailFailure ? { code: 'SYNTHETIC_FAILURE' } : detailBody; }
      else if (route === '/api/cases?page=1&pageSize=20') { body = [detailBody]; }
      else throw new Error('Unexpected test route: ' + route);
      return new Response(JSON.stringify(body), { status, headers: route === '/api/cases' && options.method === 'POST'
        ? (location === null ? {} : { Location: location || prefix + '/api/cases/' + (body?.caseId || caseId) }) : {} });
    } };
  const root = path.join(__dirname, '../EarlyInterventionCare.Api/wwwroot/js');
  for (const file of ['medical-api.js', 'staff-auth.js'])
    vm.runInNewContext(fs.readFileSync(path.join(root, file), 'utf8'), context, { filename: file });
  await new Promise(resolve => setImmediate(resolve));
  return { auth: window.StaffAuth, calls, redirects, context };
}
module.exports = { form, actor, caseId, detail, staffHarness };

// Synthetic-only paginated Guardian contract. Does not proxy any backend or database.
function createMaskedContactFixture({role='CASE_MANAGER',guardianFailure=0}={}) {
 const guardian=n=>({guardianId:'30000000-0000-4000-8000-'+String(n).padStart(12,'0'),displayName:n===1?'合○正常聯絡人':n===2?'合○全遮罩聯絡人':n===21?'合○第二頁聯絡人':'合○聯絡人'+n,phone:n===2?'******':n===3?'0000******':n===21?'0933******':'0912******',email:'s***@example.invalid',revision:n+4});
 const guardians=Array.from({length:21},(_,i)=>guardian(i+1)),cases=[],calls=[];
 const identity={...actor,username:'synth-07-contact',role,permissions:['case.read']};
 function respond(url,method='GET',body=null,headers={}){
  const u=new URL(url,'https://contact-fixture.invalid'),p=u.pathname;calls.push({path:p,query:Object.fromEntries(u.searchParams),method,body,headers});
  const result=(body,status=200,headers={})=>({body,status,headers});
  if(p==='/api/auth/me')return result(identity);
  if(p==='/api/auth/csrf')return result({requestToken:'synthetic-contact-csrf'});
  if(p==='/api/guardians'){
   if(role!=='CASE_MANAGER')return result({code:'FORBIDDEN'},403);if(guardianFailure)return result({code:'SYNTHETIC_FAILURE'},guardianFailure);
   const page=+(u.searchParams.get('page')||1),size=+(u.searchParams.get('pageSize')||20);return result(guardians.slice((page-1)*size,page*size));
  }
  if(p==='/api/cases'&&method==='POST'){
   if(role!=='CASE_MANAGER'||headers['x-earlycare-csrf']!=='synthetic-contact-csrf')return result({code:'FORBIDDEN'},403);
   const g=guardians.find(g=>g.guardianId===body?.existingPrimaryContact?.guardianId);
   if(!g||g.revision!==body.existingPrimaryContact.revision)return result({code:'REVISION_CONFLICT'},409);
   const id='20000000-0000-4000-8000-'+String(100+cases.length).padStart(12,'0');
   const row={caseId:id,caseCode:'SYNTH-CONTACT-'+String(cases.length+1).padStart(3,'0'),childName:'合○案',birthDate:body.birthDate,sex:body.sex,nationalId:body.nationalId[0]+'*******'+body.nationalId.slice(-2),address:body.address?'********':null,caseStatus:'NEW',revision:0,createdAtUtc:'2026-12-17T00:00:00Z',updatedAtUtc:'2026-12-17T00:00:00Z',primaryContact:{...g,relationship:body.existingPrimaryContact.relationship,isPrimaryContact:true,linkStatus:'ACTIVE'}};
   cases.push(row);return result(row,201,{Location:'/api/cases/'+id});
  }
  if(p==='/api/cases'&&method==='GET')return result(cases);
  if(p==='/api/cases/search')return result({items:cases,totalCount:cases.length,page:+(u.searchParams.get('page')||1),pageSize:+(u.searchParams.get('pageSize')||20)});
  const row=cases.find(c=>p==='/api/cases/'+c.caseId);if(row)return result(row);
  const owner=cases.find(c=>p.startsWith('/api/cases/'+c.caseId+'/'));
  if(owner&&p.endsWith('/parent-binding-status'))return result({caseId:owner.caseId,primaryGuardianId:owner.primaryContact.guardianId,bindingStatus:'UNBOUND'});
  if(owner&&p.endsWith('/invitation-eligibility'))return result({canIssue:false,reason:'EMAIL_NOT_APPROVED',activeInvitationExpiresAtUtc:null});
  if(owner&&p.endsWith('/tasks'))return result([]);
  if(owner&&p.endsWith('/tasks/completion'))return result({caseId:owner.caseId,totalTaskCount:0,requiredTaskCount:0,requiredSubmittedCount:0,requiredPendingCount:0,requiredInProgressCount:0,allRequiredSubmitted:false,currentRound:{assignmentRound:1,assignmentsConfirmedAtUtc:null,revision:0,caseStatus:'NEW',requiredTaskCount:0,requiredSubmittedCount:0,allRequiredSubmitted:false}});

  return result({},404);
 }
 return {guardians,cases,calls,identity,respond};
}
module.exports.createMaskedContactFixture=createMaskedContactFixture;
