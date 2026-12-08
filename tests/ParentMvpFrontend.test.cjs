'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.resolve(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const asset = name => path.join(root, 'parent-mvp/js', name);
const account = require(asset('parent-account-client.js'));
const otp = require(asset('parent-otp-client.js'));
const uid = n => '10000000-0000-4000-8000-' + String(n).padStart(12, '0');
const caseId = uid(1), taskId = uid(2), versionId = uid(3), responseId = uid(4), docId = uid(5), key = uid(6);
const expires = '2026-12-03T00:00:00Z', now = Date.parse('2026-12-02T00:00:00Z');
const reply = (data,status=200) => ({ok:status<400,status,json:async()=>data});
const scope = (name, key) => {
    const window = {};
    vm.runInNewContext(fs.readFileSync(asset(name),'utf8'), {window});
    return window[key];
};

test('both parent pages contain only existing local assets and never load Demo or staff auth', () => {
    for (const page of ['parent-mvp-login.html','parent-mvp-workspace.html']) {
        const html=fs.readFileSync(path.join(root,page),'utf8');
        assert.match(html,/form-action 'none'/);
        assert.doesNotMatch(html,/organizationCode|id="unit-code"|src="[^"]*(?:demo|staff-auth)|preview-state/);
        for (const [, url] of html.matchAll(/(?:src|href)="(\/(?:parent-mvp|images)\/[^"?]+)(?:\?[^"]*)?"/g))
            assert.ok(fs.existsSync(path.join(root,url.slice(1))),url);
        for (const [, url] of html.matchAll(/<script[^>]+src="([^"]+)"/g)) assert.match(url,/^\/parent-mvp\/js\//);
        if (page.includes('login')) {
            assert.equal((html.match(/<form[^>]*method="post"/g) || []).length,2);
            assert.match(html,/<input id="parent-otp" disabled/);
            assert.match(html,/<input id="parent-email" disabled/);
        }
    }
});

test('parent session has its own key, refuses a staff response, and clears itself', () => {
    const values=new Map([['unrelated','preserved']]);
    const paths=[];
    const window={sessionStorage:{setItem:(k,v)=>values.set(k,v),removeItem:k=>values.delete(k),getItem:k=>values.get(k)},
        location:{assign:p=>paths.push(p)}};
    vm.runInNewContext(fs.readFileSync(asset('parent-session.js'),'utf8'),{window});
    const session=window.EarlyCareParentSession;
    assert.throws(()=>session.signIn({role:'CASE_MANAGER',accessToken:'fake-staff-token'}));
    session.signIn({role:'PARENT',accessToken:'synthetic-session'});
    assert.equal(session.token(),'synthetic-session');
    assert.deepEqual(paths,['/parent-mvp-workspace.html']);
    session.signOut();
    assert.equal(session.token(),undefined);
    assert.equal(values.get('unrelated'),'preserved');
});

test('parent transport restricts routes, omits Cookie and declines redirects', async () => {
    const calls=[];
    const api=account.createClient({token:()=> 'synthetic-session'},async (url, options)=>{
        calls.push({url,options}); return reply([]);
    });
    for (const path of ['/api/cases','/api/auth/me','/api/parent/../auth/me','https://test.invalid/api/parent/profile','/api/parent/profile?redirect=true'])
        await assert.rejects(api(path), {code:'ROUTE_NOT_ALLOWED'});
    await assert.rejects(api('/api/parent/profile',{method:'PUT'}), {code:'ROUTE_NOT_ALLOWED'});
    await api('/api/parent/cases?page=1&pageSize=100');
    assert.equal(calls.length,1);
    assert.equal(calls[0].options.credentials,'omit');
    assert.equal(calls[0].options.redirect,'error');
    assert.equal(calls[0].options.headers.Authorization,'Bearer synthetic-session');
});

test('unbound parent can reach binding entry without presenting consent or querying profile', async () => {
    let consentCalls=0;
    const calls=[];
    const result=await account.bootstrap(async p=>{calls.push(p);return [];},async()=>{consentCalls++;});
    assert.deepEqual(result,{children:[],profiles:[]});
    assert.equal(consentCalls,0);
    assert.deepEqual(calls,['/api/parent/cases?page=1&pageSize=100']);
});

test('non-consent authorization errors fail closed', async () => {
    let called=false;
    await assert.rejects(account.bootstrap(async()=>{throw Object.assign(new Error('denied'),{status:403,code:'FORBIDDEN'});},
        async()=>{called=true;}),{code:'FORBIDDEN'});
    assert.equal(called,false);
});

test('OTP deadline uses the server date and monotonic elapsed time', async () => {
    let elapsed = 400;
    const serverTime = Date.parse('2026-12-08T12:30:00Z');
    const fetcher = async () => ({
        ...reply({challengeId:'challenge',expiresAtUtc:new Date(serverTime+300000).toISOString(),resendAfterSeconds:60}),
        headers: {get: name => name.toLowerCase() === 'date' ? new Date(serverTime).toUTCString() : null}
    });
    const client = otp.createClient(fetcher, () => serverTime + 600000, () => elapsed);
    const challenge = await client.request('parent@example.invalid');
    assert.equal(challenge.deadline, 300400);
    elapsed = challenge.deadline;
    await assert.rejects(client.verify('123456'), /過期/);
    const expired = otp.createClient(async () => ({
        ...await fetcher(),
        json: async () => ({challengeId:'challenge',expiresAtUtc:new Date(serverTime).toISOString(),resendAfterSeconds:60})
    }), () => serverTime - 600000);
    await assert.rejects(expired.request('parent@example.invalid'), /有效驗證資訊/);
});

test('OTP forms switch and focus after success, and stay on email after rejection', async () => {
    const serverTime = Date.parse('2026-12-08T12:30:00Z');
    for (const [page, status] of [['index.html', 200], ['parent-mvp-login.html', 200], ['index.html', 503]]) {
        const html = fs.readFileSync(path.join(root, page), 'utf8');
        let focused;
        const makeNode = () => ({
            hidden: true, listeners: new Map(), submit: {},
            addEventListener(type, callback) { this.listeners.set(type, callback); },
            querySelector() { return this.submit; },
            checkValidity: () => true, setAttribute() {}, removeAttribute() {},
            focus() { focused = this; }
        });
        const nodes = new Map([...html.matchAll(/\bid="([^"]+)"/g)].map(([, id]) => ['#' + id, makeNode()]));
        const document = {querySelector: name => nodes.get(name), addEventListener() {}};
        const window = {
            location: {protocol:'https:'}, EarlyCareParentSession: {}, performance: {now: () => 100},
            addEventListener() {},
            async fetch(route) {
                assert.equal(route, '/api/parent/auth/email/request');
                return {
                    ...reply({challengeId:'challenge',expiresAtUtc:new Date(serverTime+300000).toISOString(),resendAfterSeconds:60}, status),
                    headers: {get: () => new Date(serverTime).toUTCString()}
                };
            }
        };
        class FastDate extends Date { static now() { return serverTime + 600000; } }
        vm.runInNewContext(fs.readFileSync(asset('parent-otp-client.js'), 'utf8'), {
            window, Date:FastDate, setInterval() {}, clearInterval() {}
        });
        window.EarlyCareParentOtp.mount(window, document);
        const form = nodes.get('#parent-form');
        form.hidden = false;
        const email = nodes.get('#parent-email');
        email.value = 'parent@example.invalid';
        await form.listeners.get('submit')({preventDefault() {}});
        assert.equal(form.hidden, status === 200);
        assert.equal(nodes.get('#parent-otp-form').hidden, status !== 200);
        assert.equal(focused, nodes.get(status === 200 ? '#parent-otp' : '#parent-email'));
    }
});

test('OTP, invitation, consent, draft, submission and receipt use the parent contracts', async () => {
    const otpPaths=[];
    const code='654321';
    const challenge='a'.repeat(64);
    const otpClient=otp.createClient(async (url, options)=>{
        otpPaths.push(url);
        assert.equal(options.method,'POST');
        assert.equal(options.credentials,'omit');
        assert.equal(options.redirect,'error');
        assert.equal(options.headers.Authorization,undefined);
        if (url.endsWith('/request')) {
            assert.deepEqual(JSON.parse(options.body),{email:'parent@example.invalid'});
            return reply({challengeId:challenge,expiresAtUtc:expires,resendAfterSeconds:60});
        }
        assert.deepEqual(JSON.parse(options.body),{challengeId:challenge,code});
        return reply({role:'PARENT',accessToken:'synthetic-session'});
    },()=>now);
    await otpClient.request('parent@example.invalid');
    const signed=await otpClient.verify(code);
    assert.deepEqual(otpPaths,['/api/parent/auth/email/request','/api/parent/auth/email/verify']);

    const consentClient=scope('parent-consent-client.js','EarlyCareParentConsentClient');
    const questionnaire=scope('parent-questionnaire-client.js','EarlyCareParentQuestionnaireClient');
    const document={documentVersionId:docId,title:'Synthetic consent',version:'1',content:'Synthetic only',contentHash:'a'.repeat(64),scopeCode:'CASE'};
    const seen=[];
    const persisted={bound:false,agreed:false,revision:'0',submitted:false};
    const body={questionnaireVersionId:versionId,respondentName:'Synthetic parent',filledOn:'2026-12-02',observation:null,
        answers:[{questionId:'q1',optionValue:'yes'}],respondentRelationship:'MOTHER'};
    const receipt={taskId,questionnaireVersionId:versionId,responseId,submittedAtUtc:expires,taskStatus:'SUBMITTED',replayed:false};
    const api=account.createClient({token:()=>signed.accessToken,signOut(){}},async (url, options)=>{
        seen.push(url);
        assert.equal(options.credentials,'omit');
        const method=options.method || 'GET';
        const payload=options.body?JSON.parse(options.body):null;
        if (url==='/api/parent/bindings') {
            assert.deepEqual(payload,{invitationCode:'synthetic-invite'});
            persisted.bound=true; return reply({caseId});
        }
        if (url.startsWith('/api/parent/cases?')) return !persisted.bound?reply([]):
            persisted.agreed?reply([{caseId,relationships:[]}]):reply({code:'CONSENT_REQUIRED'},403);
        if (url.endsWith('/consent/context')) return reply({document,targets:[{caseId,consentId:null,dataUseDecision:'UNDECIDED',teacherParticipation:'UNDECIDED'}]});
        if (url.endsWith('/consent')) {
            assert.equal(payload.caseId,caseId); assert.equal(payload.teacherParticipation,'DECLINED');
            persisted.agreed=true;return reply({...payload,consentId:uid(10),recordedAtUtc:expires,replayed:false});
        }
        if (url.endsWith('/profile')) return reply([]);
        if (url.endsWith('/tasks')) return reply([{taskId,caseId,questionnaireId:uid(9),questionnaireVersionId:versionId,
            questionnaireTitle:'Synthetic questionnaire',versionNumber:'1',respondentRole:'PARENT',taskStatus:'PENDING',assignmentRound:1,isRequired:true}]);
        if (url.endsWith('/questionnaire')) return reply({taskId,questionnaireId:uid(9),questionnaireVersionId:versionId,
            title:'Synthetic questionnaire',versionNumber:'1',questions:[{questionId:'q1',text:'Example',type:'singleChoice',
                order:1,requiredOnSubmit:true,options:[{value:'yes',label:'Yes'}]}]});
        if (url.endsWith('/draft')) {
            if (method==='PUT') { assert.equal(payload.expectedRevision,'0'); persisted.revision='1'; }
            const fields = persisted.revision==='1'?body:{...body,respondentName:null,filledOn:null,answers:[],respondentRelationship:null};
            return reply({...fields,taskId,revision:persisted.revision,updatedAtUtc:persisted.revision==='1'?expires:null,
                taskStatus:persisted.revision==='1'?'IN_PROGRESS':'PENDING'});
        }
        if (url.endsWith('/submit')) {
            assert.equal(options.headers['Idempotency-Key'],key); assert.equal(payload.expectedRevision,'1');
            persisted.submitted=true;return reply(receipt);
        }
        if (url.endsWith('/receipt') && persisted.submitted) return reply(receipt);
        throw Error('Unexpected route');
    });
    assert.equal((await account.bootstrap(api,async()=>assert.fail('Consent before binding'))).children.length,0);
    await api('/api/parent/bindings',{method:'POST',body:JSON.stringify({invitationCode:'synthetic-invite'})});
    const initial=await account.bootstrap(api,async api=>{
        const client=consentClient.create(api,()=>key);
        const ctx=await client.load();
        await client.save(ctx.document,ctx.targets[0],'AGREED','DECLINED');
    });
    assert.equal(initial.children[0].caseId,caseId);
    assert.equal((await account.loadTasks(api,caseId))[0].taskId,taskId);
    assert.equal((await account.loadDefinition(api,taskId)).questionnaireVersionId,versionId);
    const form=questionnaire.create(api,()=>key);
    assert.equal((await form.draft(taskId)).revision,'0');
    assert.equal((await form.save(taskId,body)).revision,'1');
    assert.equal((await form.submit(taskId,body)).responseId,responseId);
    assert.equal((await form.receipt(taskId,versionId)).responseId,responseId);
    assert.equal(seen.filter(p=>p.endsWith('/submit')).length,1);
});
