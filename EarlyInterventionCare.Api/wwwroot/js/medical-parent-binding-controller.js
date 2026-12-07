(function (root, factory) {
    const common = typeof module === "object" && module.exports;
    const value = factory(common ? require("./medical-parent-binding.js") : root.MedicalParentBinding,
        common ? require("./medical-parent-binding-api.js") : root.MedicalParentBindingCandidate);
    if (common) module.exports = value; else root.MedicalParentBindingController = value;
})(typeof window === "object" ? window : globalThis, function (binding, candidate) {
    "use strict";
    // Explicit isolated mounting only. Product pages do not import or enable this controller.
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
        let disposed = false, copying = false, bindingStatus = null, loadingStatus = false, statusError = '', epoch = 0;
        const statusKey=()=>JSON.stringify(getContext());
        const reload=doc.createElement('button');reload.type='button';reload.className='contact-secondary-button';reload.textContent='重新查詢綁定狀態';generate.parentElement.append(reload);
        async function loadStatus(){
            if(!client.status||loadingStatus||disposed)return;
            const c=getContext(),k=statusKey(),e=++epoch;bindingStatus=null;statusError='';
            if(!c){statusError='您沒有查閱綁定狀態的權限。';render();return;}
            loadingStatus=true;render();
            try{const v=await client.status(c.caseId);if(!disposed&&e===epoch&&k===statusKey()){
                bindingStatus=v;if(v.bindingStatus!=='UNBOUND'||v.primaryGuardianId!==c.guardianId)flow.clear();
            }}catch(error){if(e===epoch&&k===statusKey())statusError='無法查詢綁定狀態，請重新查詢。';}
            finally{if(e===epoch){loadingStatus=false;render();}}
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
                reload.disabled=loadingStatus||state.phase==='loading';
            }
            copy.disabled = copying || !view.code;
            message.textContent = state.phase === "idle" ? "邀請碼僅於核發時顯示；若曾核發，請先查核原結果，勿重複核發。" :
                state.phase === "error" ? state.message : view.message;
            if(statusError)message.textContent=statusError;
        }
        async function issue() {
            if (generate.disabled || disposed) return;
            const pending = flow.issue(); render(); await pending; render();
        }
        async function copyInvitation() {
            if (copy.disabled || disposed) return;
            const original = flow.snapshot().invitation?.invitationId;
            copying = true; render();
            const feedback = await binding.copyCode(() => flow.snapshot(), viewWindow.navigator?.clipboard, now);
            copying = false; render();
            if (!disposed && original && flow.snapshot().invitation?.invitationId === original) message.textContent = feedback;
        }
        function clear() { epoch++;loadingStatus=false;bindingStatus=null;statusError='';flow.clear(); code.textContent = "目前無可顯示的邀請碼"; render(); }
        generate.addEventListener("click", issue); copy.addEventListener("click", copyInvitation);
        const refresh = () => { clear();void loadStatus(); };
        reload.addEventListener("click",loadStatus);
        for (const name of ["staff-authenticated", "staff-permissions-changed", "medical-case-context-changed"])
            targets.forEach(target => target.addEventListener(name, refresh));
        viewWindow.addEventListener("pagehide", clear);
        const timer = viewWindow.setInterval(render, intervalMs); render();void loadStatus();
        return Object.freeze({ refresh, dispose() {
            clear(); disposed = true; generate.disabled = copy.disabled = true;
            viewWindow.clearInterval(timer); viewWindow.removeEventListener("pagehide", clear);
            for (const name of ["staff-authenticated", "staff-permissions-changed", "medical-case-context-changed"])
                targets.forEach(target => target.removeEventListener(name, refresh));
            generate.removeEventListener("click", issue); copy.removeEventListener("click", copyInvitation); row.remove();reload.remove();
        } });
    }
    return Object.freeze({ attach });
});
