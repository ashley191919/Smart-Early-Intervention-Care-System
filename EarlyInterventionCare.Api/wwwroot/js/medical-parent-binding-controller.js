(function (root, factory) {
    const common = typeof module === "object" && module.exports;
    const value = factory(common ? require("./medical-parent-binding.js") : root.MedicalParentBinding,
        common ? require("./medical-parent-binding-api.js") : root.MedicalParentBindingCandidate);
    if (common) module.exports = value; else root.MedicalParentBindingController = value;
})(typeof window === "object" ? window : globalThis, function (binding, candidate) {
    "use strict";
    // Authenticated case detail mounts this controller with the shared Cookie/CSRF client.
    function attach(card, { client, getContext, enabled = false, now = Date.now,
        events = card.ownerDocument, intervalMs = 1000 } = {}) {
        if (!enabled) return Object.freeze({ refresh() {}, dispose() {} });
        const flow = candidate.createFlow({ client, getContext });
        const [generate, copy] = card.querySelectorAll(".parent-binding-actions button");
        const [status, code] = card.querySelectorAll("dl dd");
        const viewWindow = card.ownerDocument.defaultView, targets = [...new Set([events, viewWindow])];
        const doc = card.ownerDocument, row = doc.createElement("div"), label = doc.createElement("dt"), expiry = doc.createElement("dd");
        label.textContent = "有效期限"; row.append(label, expiry); card.querySelector("dl").append(row);
        const message = card.querySelector(".parent-binding-feedback");
        let disposed = false, copying = false, bindingStatus = null, eligibility = null, loadingStatus = false, statusError = '', epoch = 0, queuedStatus = false, checkedExpiry = null;
        const statusKey=()=>JSON.stringify(getContext());
        async function loadStatus(){
            if(!client.status||disposed)return;
            if(loadingStatus){queuedStatus=true;return;}
            const c=getContext(),k=statusKey(),e=++epoch;bindingStatus=null;eligibility=null;statusError='';
            if(!c){statusError='您沒有查閱綁定狀態的權限。';render();return;}
            loadingStatus=true;render();
            try{const [v,eligible]=await Promise.all([client.status(c.caseId),client.eligibility&&c.guardianId?client.eligibility(c.caseId,c.guardianId):null]);if(!disposed&&e===epoch&&k===statusKey()){
                bindingStatus=v;eligibility=eligible;if(v.bindingStatus!=='UNBOUND'||v.primaryGuardianId!==c.guardianId)flow.clear();
            }}catch(error){if(e===epoch&&k===statusKey())statusError='無法查詢綁定狀態，請重新查詢。';}
            finally{if(e===epoch){loadingStatus=false;render();if(queuedStatus){queuedStatus=false;void loadStatus();}}}
        }
        function render() {
            if (disposed) return;
            const state = flow.snapshot(), view = binding.present(state, now());
            status.textContent = view.status; code.textContent = view.code || "目前無可顯示的邀請碼";
            expiry.textContent = view.expires || "未提供";
            generate.disabled = getContext()?.role !== "CASE_MANAGER" || state.phase === "loading" ||
                state.phase === "ready" || state.uncertain === true || [401,403,404,409].includes(state.errorStatus);
            if(client.status){
                status.textContent=loadingStatus?'正在查詢…':bindingStatus?({BOUND:'已綁定',UNBOUND:'尚未綁定',NO_PRIMARY_CONTACT:'無主要聯絡人'}[bindingStatus.bindingStatus]):'未提供';
                generate.disabled ||= loadingStatus||bindingStatus?.bindingStatus!=='UNBOUND'||bindingStatus?.primaryGuardianId!==getContext()?.guardianId;
            }
            if(client.eligibility)generate.disabled ||= !eligibility?.canIssue;
            copy.disabled = copying || !view.code;
            message.textContent = state.phase === "idle" ? "邀請碼僅於核發時顯示；若曾核發，請先查核原結果，勿重複核發。" :
                state.phase === "error" ? state.message : view.message;
            if(eligibility&&!eligibility.canIssue){
                const reasons={ALREADY_BOUND:'家長已綁定',NO_ACTIVE_PRIMARY_CONTACT:'無有效主要聯絡人',EMAIL_INVALID_OR_MISSING:'請先確認聯絡人的 Email',EMAIL_NOT_APPROVED:'此 Email 目前無法核發邀請',PARENT_ACCOUNT_UNAVAILABLE:'尚無可使用的家長帳號',INVITATION_ALREADY_ACTIVE:'已有有效邀請，請使用原邀請碼'};
                message.textContent=reasons[eligibility.reason]||'目前不符合核發資格';
                if(eligibility.activeInvitationExpiresAtUtc){expiry.textContent=new Date(eligibility.activeInvitationExpiresAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'});status.textContent='邀請有效中';}
            }
            if(statusError)message.textContent=statusError;
            const invite=state.invitation;
            if(invite?.expiresAt&&Date.parse(invite.expiresAt)<=now()&&checkedExpiry!==invite.invitationId){
                checkedExpiry=invite.invitationId;void loadStatus();
            }
        }
        async function issue() {
            if (generate.disabled || disposed) return;
            const pending = flow.issue(); render(); await pending; render();await loadStatus();
        }
        async function copyInvitation() {
            if (copy.disabled || disposed) return;
            const original = flow.snapshot().invitation?.invitationId;
            copying = true; render();
            const feedback = await binding.copyCode(() => flow.snapshot(), viewWindow.navigator?.clipboard, now);
            copying = false; render();
            if (!disposed && original && flow.snapshot().invitation?.invitationId === original) message.textContent = feedback;
        }
        function clear() { epoch++;loadingStatus=false;bindingStatus=null;eligibility=null;statusError='';queuedStatus=false;checkedExpiry=null;flow.clear(); code.textContent = "目前無可顯示的邀請碼"; render(); }
        generate.addEventListener("click", issue); copy.addEventListener("click", copyInvitation);
        const refresh = () => { clear();void loadStatus(); };
        // Same-scope recovery preserves one-time codes and uncertain-POST guards.
        const recover = () => { void loadStatus(); };
        viewWindow.addEventListener('focus',recover);viewWindow.addEventListener('online',recover);
        for (const name of ["staff-authenticated", "staff-permissions-changed", "medical-case-context-changed"])
            targets.forEach(target => target.addEventListener(name, refresh));
        viewWindow.addEventListener("pagehide", clear);
        const timer = viewWindow.setInterval(render, intervalMs); render();void loadStatus();
        return Object.freeze({ refresh, dispose() {
            clear(); disposed = true; generate.disabled = copy.disabled = true;
            viewWindow.clearInterval(timer); viewWindow.removeEventListener("pagehide", clear);
            viewWindow.removeEventListener('focus',recover);viewWindow.removeEventListener('online',recover);
            for (const name of ["staff-authenticated", "staff-permissions-changed", "medical-case-context-changed"])
                targets.forEach(target => target.removeEventListener(name, refresh));
            generate.removeEventListener("click", issue); copy.removeEventListener("click", copyInvitation); row.remove();
        } });
    }
    return Object.freeze({ attach });
});
