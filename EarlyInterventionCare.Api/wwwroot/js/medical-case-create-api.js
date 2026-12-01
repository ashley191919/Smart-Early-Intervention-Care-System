(() => {
    "use strict";
    if (window.MedicalCaseMode?.mode !== "api") return;
    const form = document.getElementById("case-create-form");
    if (!form) return;
    const submit = document.getElementById("create-case-submit");
    const feedback = document.getElementById("case-create-feedback");
    const canCreate = () => !window.MedicalCaseMode.invalid &&
        window.StaffAuth?.getCurrentUser()?.role === "CASE_MANAGER";
    const showAccess = () => {
        const allowed = canCreate();
        form.querySelectorAll("input,select").forEach(field => { field.disabled = !allowed; });
        submit.disabled = !allowed || ["submitting", "created", "uncertain"].includes(flow?.snapshot().phase);
        if (!allowed) {
            feedback.hidden = false;
            feedback.classList.add("is-error");
            feedback.textContent = window.StaffAuth?.getCurrentUser()
                ? "您無法執行此項操作。" : "正在確認登入狀態，請稍候。";
        } else if (feedback.textContent === "正在確認登入狀態，請稍候。") feedback.hidden = true;
        document.dispatchEvent(new CustomEvent("medical-create-access-changed"));
    };
    let flow, client;
    // Session/navigation must initialize even when the creation transport is unavailable.
    // Reuse an existing Session owner or a pending script instead of loading it twice.
    if (!window.StaffAuth && !document.querySelector('script[src*="/staff-auth.js"]')) {
        const script = document.createElement("script");
        script.src = "js/staff-auth.js";
        script.onerror = () => { feedback.hidden = false; feedback.textContent = "無法確認登入狀態，請重新載入。"; };
        document.head.append(script);
    }
    try {
        client = window.MedicalCaseCreateDraft.createPreparationClient({
            source: "api", origin: location.origin,
            adapter: window.MedicalCaseCreateDraft.createContractAdapter(),
            cookieFetch: (...args) => window.StaffAuth.cookieFetch(...args)
        });
        flow = window.MedicalCaseCreateDraft.createSubmission({ client, canCreate,
            getSession: () => window.StaffAuth?.getCurrentUser(),
            navigate: href => location.assign(href) });
    } catch {
        feedback.hidden = false;
        feedback.textContent = "請透過本系統的 HTTPS 網址新增個案。";
        form.querySelectorAll("input,select,button").forEach(field => { field.disabled = true; });
        return;
    }
    window.MedicalCaseCreateApi = Object.freeze({ canCreate,
        guardians: (...args) => {
            if (!canCreate()) return Promise.reject(new window.MedicalApi.MedicalApiError(403, "FORBIDDEN"));
            return client.guardians(...args);
        },
        submit: input => flow.submit(input),
        refresh: () => window.StaffAuth.requireStaffSession()
    });
    document.addEventListener("staff-authenticated", showAccess);
    document.addEventListener("staff-permissions-changed", showAccess);
    showAccess();
})();
