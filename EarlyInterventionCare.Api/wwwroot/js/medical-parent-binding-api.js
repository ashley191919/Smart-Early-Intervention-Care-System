(function (root, factory) {
    "use strict";
    const api = factory();
    if (typeof module === "object" && module.exports) module.exports = api;
    else root.MedicalParentBindingCandidate = api;
})(typeof window === "object" ? window : globalThis, function () {
    "use strict";
    // A-contract confirmed by 1628974; opt-in client is mounted only on authenticated API Case detail.
    // Wire POST success does not prove a parent account has bound the child.
    const uuid = value => typeof value === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(value);
    const messages = { 401: "登入已逾時，請重新登入。", 403: "您沒有核發邀請碼的權限。",
        404: "無法核發此個案的家長綁定邀請，請確認聯絡人與院所資料。",
        409: "已有有效邀請或資料狀態已變更，請先查核，勿重複核發。",
        429: "操作過於頻繁，請稍後再試。", 503: "邀請服務暫時無法使用，請先查核核發結果。" };
    class CandidateError extends Error {
        constructor(status, code, uncertain = false) {
            super(messages[status] || (uncertain ? "無法確認核發結果，請先查核，勿重複核發。" : "無法取得有效邀請資料，請先查核核發結果。"));
            this.status = status; this.code = code; this.uncertain = uncertain;
        }
    }
    function adaptResponse(value, caseId, guardianId, now = Date.now()) {
        if (!uuid(caseId) || !uuid(guardianId) || !value || !uuid(value.invitationId) ||
            typeof value.invitationCode !== "string" || !/^[0-9A-F]{32}$/.test(value.invitationCode) ||
            typeof value.expiresAtUtc !== "string" || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?Z$/.test(value.expiresAtUtc) ||
            !Number.isFinite(Date.parse(value.expiresAtUtc)) ||
            new Date(value.expiresAtUtc).toISOString().slice(0, 19) !== value.expiresAtUtc.slice(0, 19) ||
            Date.parse(value.expiresAtUtc) <= now)
            throw new CandidateError(0, "INVALID_RESPONSE", true);
        // Only locally scoped request IDs and the three candidate response fields are retained.
        return Object.freeze({ caseId, guardianId, invitationId: value.invitationId,
            status: "ACTIVE", code: value.invitationCode, expiresAt: value.expiresAtUtc });
    }
    function createCandidateClient({ cookieFetch, allowCandidateRequests = false, now = Date.now } = {}) {
        async function eligibility(caseId,guardianId){
            if(!allowCandidateRequests||typeof cookieFetch!=='function'||!uuid(caseId)||!uuid(guardianId))throw new CandidateError(403);
            let r;try{r=await cookieFetch(`/api/cases/${caseId}/guardians/${guardianId}/invitation-eligibility`,{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});}catch{throw new CandidateError(0);}
            if(r.status!==200)throw new CandidateError(r.status);
            let v;try{v=await r.json();}catch{throw new CandidateError(0);}
            if(typeof v?.canIssue!=='boolean'||!(v.reason===null||typeof v.reason==='string')||!(v.activeInvitationExpiresAtUtc===null||typeof v.activeInvitationExpiresAtUtc==='string'&&Number.isFinite(Date.parse(v.activeInvitationExpiresAtUtc))))throw new CandidateError(0);
            return v;
        }
        return Object.freeze({eligibility, async status(caseId) {
            if (!allowCandidateRequests || typeof cookieFetch !== 'function' || !uuid(caseId)) throw new CandidateError(403);
            let r;try {r=await cookieFetch(`/api/cases/${caseId}/parent-binding-status`,{method:'GET',headers:{Accept:'application/json'},cache:'no-store',redirect:'error'});}catch{throw new CandidateError(0);}
            if(r.status!==200)throw new CandidateError(r.status);
            let v;try{if(!r.headers.get('content-type')?.includes('application/json'))throw Error();v=await r.json();}catch{throw new CandidateError(0);}
            if(v?.caseId!==caseId||!['BOUND','UNBOUND','NO_PRIMARY_CONTACT'].includes(v.bindingStatus)||
                (v.bindingStatus==='NO_PRIMARY_CONTACT'?v.primaryGuardianId!==null:!uuid(v.primaryGuardianId)))throw new CandidateError(0);
            return {caseId,primaryGuardianId:v.primaryGuardianId,bindingStatus:v.bindingStatus};
        }, async issue(caseId, guardianId) {
            if (!allowCandidateRequests || typeof cookieFetch !== "function") throw new CandidateError(0, "CONTRACT_NOT_CONFIRMED");
            if (!uuid(caseId) || !uuid(guardianId)) throw new CandidateError(400, "INVALID_INPUT");
            const eligible=await eligibility(caseId,guardianId);if(!eligible.canIssue)throw new CandidateError(409,eligible.reason);
            let response;
            try {
                // Future product integration must inject StaffAuth.cookieFetch (Cookie/CSRF owner).
                response = await cookieFetch(`/api/cases/${caseId}/guardians/${guardianId}/invitations`,
                    { method: "POST", headers: { Accept: "application/json" }, cache: "no-store", redirect: "error" });
            } catch { throw new CandidateError(0, "OUTCOME_UNKNOWN", true); }
            if (response.status !== 200) throw new CandidateError(response.status, "ISSUE_FAILED", response.status >= 500 || response.status < 400);
            try {
                if (!response.headers.get("content-type")?.toLowerCase().includes("application/json")) throw new Error();
                return adaptResponse(await response.json(), caseId, guardianId, now());
            } catch { throw new CandidateError(0, "INVALID_RESPONSE", true); }
        } });
    }
    function createFlow({ client, getContext }) {
        let version = 0, pending = false, scope = "", state = { phase: "idle" };
        function key() { const c = getContext(); return c && uuid(c.caseId) && uuid(c.guardianId) &&
            typeof c.sessionKey === "string" && c.sessionKey && c.role === "CASE_MANAGER" ?
            JSON.stringify([c.caseId, c.guardianId, c.sessionKey]) : ""; }
        function clear() { version++; pending = false; scope = ""; state = { phase: "idle" }; }
        function snapshot() {
            if (scope && key() !== scope) clear();
            return { ...state, invitation: state.invitation ? { ...state.invitation } : null };
        }
        async function issue() {
            snapshot();
            if (pending || state.phase === "ready" || state.uncertain || state.errorStatus === 409) return snapshot();
            const context = getContext(), currentScope = key();
            if (!currentScope) { clear(); state = { phase: "error", errorStatus: 403, message: messages[403] }; return snapshot(); }
            scope = currentScope; const request = ++version; pending = true;
            state = { phase: "loading" };
            try {
                const invitation = await client.issue(context.caseId, context.guardianId);
                if (request !== version || key() !== currentScope) { if (request === version) clear(); return snapshot(); }
                state = { source: "api", phase: "ready", authorized: true, caseId: context.caseId, invitation };
            } catch (error) {
                if (request !== version || key() !== currentScope) { if (request === version) clear(); return snapshot(); }
                state = { phase: "error", errorStatus: error.status || 0, uncertain: !(error instanceof CandidateError) || error.uncertain === true,
                    message: error instanceof CandidateError ? error.message : "無法確認核發結果，請先查核。" };
            } finally { if (request === version) pending = false; }
            return snapshot();
        }
        return Object.freeze({ issue, snapshot, clear });
    }
    return Object.freeze({ adaptResponse, createCandidateClient, createFlow, CandidateError });
});
