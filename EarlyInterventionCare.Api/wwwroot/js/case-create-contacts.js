(() => {
    "use strict";
    const form = document.getElementById("case-create-form");
    if (!form || !window.MedicalContactSelection) return;
    const get = id => document.getElementById(id);
    const apiMode = window.MedicalCaseMode?.mode === "api" || new URLSearchParams(location.search).has("source") || window.MedicalApiConfig?.caseSource === "api";
    const allowed = () => apiMode ? window.MedicalCaseCreateApi?.canCreate() === true :
        window.MedicalDemoAccess?.active === true && window.MedicalDemoAccess.can("case.create");
    // API traffic goes exclusively through StaffAuth; synthetic transport remains Demo-only.
    const preview = apiMode ? window.MedicalCaseCreateApi : allowed() ? window.MedicalCaseCreatePreview : null;
    const hasContactSource = typeof preview?.guardians === "function";
    const picker = get("contact-picker"), relation = get("existingRelationship");
    const radios = [...form.querySelectorAll('[name="contactMode"]')];
    const newFields = [...get("new-contact-fields").querySelectorAll("input,select")];
    let busy = false, locked = false;
    const store = window.MedicalContactSelection.createStore({ canSelect: allowed,
        loadPage: preview?.guardians, onChange: render });
    const text = (tag, value) => { const el = document.createElement(tag); el.textContent = value; return el; };
    function render(state) {
        const existing = state.mode === "existing";
        get("new-contact-fields").hidden = existing;
        get("existing-contact-fields").hidden = !existing;
        newFields.forEach(field => { field.disabled = existing || busy || locked || !allowed(); });
        relation.disabled = !existing || busy || locked || !allowed(); relation.value = state.relationship;
        radios.forEach(radio => { radio.checked = radio.value === state.mode;
            radio.disabled = !allowed() || busy || locked || radio.value === "existing" && !hasContactSource; });
        get("contact-selection-unavailable").hidden = hasContactSource || !allowed();
        get("choose-contact").disabled = !allowed() || !hasContactSource || busy || locked;
        get("choose-contact").textContent = state.selected ? "重新選擇聯絡人" : "選擇聯絡人";
        const summary = get("selected-contact"); summary.replaceChildren();
        if (!state.selected) summary.textContent = "尚未選擇聯絡人";
        else {
            const dl = document.createElement("dl");
            for (const [label, value] of [["姓名", state.selected.displayName], ["手機", state.selected.phone], ["Email", state.selected.email || "未提供"]])
                dl.append(text("dt", label), text("dd", value));
            summary.append(dl);
        }
        get("contact-page-number").textContent = `第 ${state.page} 頁`;
        const visible = store.visible(), loading = state.phase === "loading";
        get("contact-list-status").textContent = state.error || (loading ? "正在讀取聯絡人…" :
            state.phase === "ready" ? visible.length ? `目前頁面顯示 ${visible.length} 筆` : state.query ? "目前頁面沒有符合的聯絡人" : "此頁沒有聯絡人" : "請查詢聯絡人");
        get("contact-list").replaceChildren();
        for (const row of visible) {
            const li = document.createElement("li"), copy = document.createElement("div");
            copy.append(text("strong", row.displayName), text("small", row.phone), text("small", row.email || "Email 未提供"));
            const button = text("button", state.selected?.guardianId === row.guardianId ? "已選擇" : "選擇");
            button.type = "button"; button.className = "create-secondary-button"; button.disabled = !allowed() || busy || locked;
            button.setAttribute("aria-label", `選擇 ${row.displayName} ${row.phone}`);
            button.addEventListener("click", () => {
                if (!allowed() || busy || locked) return;
                store.choose(row.guardianId); relation.value = ""; get("existing-contact-error").hidden = true;
                picker.close(); get("choose-contact").focus();
            });
            li.append(copy, button); get("contact-list").append(li);
        }
        get("contacts-previous").disabled = loading || state.page <= 1 || !allowed();
        get("contacts-next").disabled = loading || state.phase !== "ready" || state.rows.length < state.pageSize || state.page >= 100000 || !allowed();
        get("reload-contacts").disabled = loading || !allowed();
    }
    function validate() {
        if (!allowed()) {
            const feedback = get("case-create-feedback"); feedback.textContent = "您無法執行此項操作。"; feedback.hidden = false; return false;
        }
        const state = store.snapshot();
        if (state.mode !== "existing") return true;
        const valid = Boolean(state.selected && ["father", "mother", "grandparent", "relative", "guardian", "caregiver", "other"].includes(state.relationship));
        get("existing-contact-error").textContent = state.selected ? "請選擇與本次兒童的關係。" : "請選擇並確認聯絡人。";
        get("existing-contact-error").hidden = valid;
        if (!valid) (state.selected ? relation : get("choose-contact")).focus();
        return valid;
    }
    radios.forEach(radio => radio.addEventListener("change", () => {
        if (!allowed() || busy || locked || radio.value === "existing" && !hasContactSource) return;
        store.mode(radio.value); get("case-create-feedback").hidden = true;
        get("existing-contact-error").hidden = true;
    }));
    relation.addEventListener("change", () => { if (allowed() && !busy && !locked) store.relationship(relation.value); });
    async function load(page) {
        if (!allowed() || !hasContactSource || busy || locked) return;
        get("contact-page-search").value = "";
        await store.load(page);
        if (apiMode && !window.StaffAuth?.getCurrentUser()) {
            if (window.StaffAuth?.getPermissionState() !== "expired") await preview.refresh();
            const feedback = get("case-create-feedback");
            feedback.hidden = false; feedback.classList.add("is-error");
            feedback.textContent = "無法讀取聯絡人清單，請重新查詢。";
            feedback.scrollIntoView({ block: "nearest" });
        }
    }
    get("choose-contact").addEventListener("click", () => {
        if (!allowed() || !hasContactSource || busy || locked) return;
        picker.showModal(); void load(1);
    });
    get("close-contact-picker").addEventListener("click", () => { picker.close(); get("choose-contact").focus(); });
    get("contact-page-search").addEventListener("input", event => { if (allowed()) store.search(event.target.value); });
    get("reload-contacts").addEventListener("click", () => void load(store.snapshot().page));
    get("contacts-previous").addEventListener("click", () => void load(store.snapshot().page - 1));
    get("contacts-next").addEventListener("click", () => void load(store.snapshot().page + 1));
    // The selected source owns submission; the default Demo never sends API requests.
    if (preview || apiMode) form.addEventListener("submit", async event => {
        event.preventDefault(); event.stopImmediatePropagation();
        if (!allowed() || busy || locked || !validate()) return;
        const input = {};
        form.querySelectorAll(".create-field-control").forEach(field => { if (!field.disabled) input[field.name] = field.value; });
        Object.assign(input, store.input());
        const feedback = get("case-create-feedback");
        busy = true; render(store.snapshot()); get("create-case-submit").disabled = true;
        let result;
        try { result = await preview.submit(input); }
        catch { result = { ok: false, outcomeUnknown: true, message: "無法確認新增結果，請先查核，勿重複送出。" }; }
        if (["REVISION_CONFLICT", "GUARDIAN_NOT_FOUND"].includes(result.code)) store.invalidate();
        locked = Boolean(result.ok || result.outcomeUnknown); busy = false;
        feedback.hidden = false; feedback.classList.toggle("is-error", !result.ok);
        feedback.textContent = result.ok ? (apiMode ? "已建立個案，正在開啟詳細資料。" : "資料檢查完成。") : result.message;
        if (apiMode && !result.ok && Object.keys(result.fields || {}).length) {
            for (const [id, message] of Object.entries(result.fields)) {
                const error = get(id + "-error"), field = get(id);
                if (error) { error.textContent = message; error.hidden = false; }
                field?.setAttribute("aria-invalid", "true");
            }
        }
        if (apiMode && !result.ok && !locked && result.status !== 401 && !window.StaffAuth?.getCurrentUser()) await preview.refresh();
        render(store.snapshot()); get("create-case-submit").disabled = locked || !allowed();
        if (!result.ok) feedback.scrollIntoView({ block: "nearest" });
    });
    if (apiMode) form.addEventListener("input", event => {
        const field = event.target, error = get(field.id + "-error");
        if (error) { error.hidden = true; field.setAttribute("aria-invalid", "false"); }
    });
    document.addEventListener("medical-create-access-changed", () => {
        if (!allowed()) {
            store.invalidate();
            if (picker.open) picker.close();
        }
        render(store.snapshot());
    });
    window.MedicalCreateContacts = Object.freeze({ validate });
    render(store.snapshot());
})();
