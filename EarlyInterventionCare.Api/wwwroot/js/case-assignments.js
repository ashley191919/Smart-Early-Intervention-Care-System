(() => {
    "use strict";
    // Fail closed before loading any Demo people, including invalid/duplicate URL source markers.
    if (window.MedicalCaseMode?.mode !== "demo" || window.MedicalCaseMode.invalid) return;
    const panel = document.getElementById("detail-panel-assignments");
    if (!panel) return;
    const caseId = panel.dataset.caseId;
    const edit = document.getElementById("assignment-modal"), confirm = document.getElementById("assignment-confirm-modal");
    const content = document.getElementById("assignment-content"), message = document.getElementById("assignment-access");
    const list = document.getElementById("assignment-list"), empty = document.getElementById("assignment-empty");
    const add = document.getElementById("assignment-add"), search = document.getElementById("assignment-search");
    const feedback = document.getElementById("assignment-feedback");
    const selectedCount = document.getElementById("assignment-selected-count");
    const getRole = () => window.MedicalDemoAccess?.active ? window.MedicalDemoAccess.actor?.role : window.StaffAuth?.getCurrentUser()?.role;
    const canManage = () => window.MedicalCaseMode?.mode === "demo" && !window.MedicalCaseMode.invalid &&
        (window.MedicalDemoAccess?.active ? window.MedicalDemoAccess.can("assignment.manage", caseId) : getRole() === "CASE_MANAGER");
    let store = null, draft = null, intent = null, loading = false;
    const node = (tag, text, className) => {
        const value = document.createElement(tag); if (text !== undefined) value.textContent = text;
        if (className) value.className = className; return value;
    };
    function render() {
        const allowed = canManage() && store;
        content.hidden = !allowed; add.hidden = !allowed; message.hidden = Boolean(allowed);
        list.replaceChildren();
        if (!allowed) { message.textContent = "無法使用此項操作。"; return; }
        const stats = store.stats(caseId);
        for (const [key, value] of Object.entries(stats)) document.getElementById("assignment-count-" + key).textContent = value;
        const rows = store.rows(caseId); empty.hidden = rows.length > 0; list.hidden = rows.length === 0;
        rows.forEach(person => {
            const item = node("li", undefined, "assignment-person");
            const identity = node("div", undefined, "assignment-person-identity");
            const copy = node("div"); copy.append(node("strong", person.name), node("span", person.specialty, "assignment-specialty"));
            const avatar = node("span", person.name.slice(0, 1), "case-avatar"); avatar.setAttribute("aria-hidden", "true");
            identity.append(avatar, copy);
            const remove = node("button", "解除分配", "contact-secondary-button assignment-remove"); remove.type = "button";
            remove.setAttribute("aria-label", "解除分配：" + person.name);
            remove.addEventListener("click", () => {
                if (!canManage()) return;
                intent = { kind: "remove", id: person.id }; openConfirm(person.name + " · " + person.specialty);
            });
            item.append(identity, remove); list.append(item);
        });
    }
    function renderOptions() {
        if (!draft || !canManage()) return;
        const values = draft.options(search.value);
        for (const category of ["DOCTOR", "THERAPIST"]) {
            const target = document.getElementById("assignment-options-" + category); target.replaceChildren();
            values.filter(person => person.category === category).forEach(person => {
                const label = node("label", undefined, "assignment-option");
                const check = node("input"); check.type = "checkbox"; check.value = person.id; check.checked = person.selected;
                const copy = node("span"); copy.append(node("strong", person.name), node("small", person.specialty));
                check.addEventListener("change", () => {
                    if (!canManage() || !draft) return;
                    draft.select(person.id, check.checked); selectedCount.textContent = draft.count();
                });
                label.append(check, copy); target.append(label);
            });
            if (!target.children.length) target.append(node("p", "沒有符合搜尋條件的人員", "assignment-search-empty"));
        }
        selectedCount.textContent = draft.count();
    }
    function openEdit(keepDraft = false) {
        if (!canManage() || !store || edit.open || confirm.open) return;
        if (!keepDraft) { draft = store.begin(caseId); search.value = ""; }
        feedback.hidden = true; renderOptions(); edit.showModal(); search.focus();
    }
    function cancelEdit() {
        if (draft && canManage()) draft.cancel(); draft = null; edit.close();
    }
    function openConfirm(summary) {
        document.getElementById("assignment-confirm-summary").textContent = summary;
        if (edit.open) edit.close();
        confirm.showModal(); document.getElementById("assignment-confirm-cancel").focus();
    }
    function cancelConfirm() {
        const previous = intent; intent = null; confirm.close();
        if (previous?.kind === "save" && canManage()) openEdit(true);
    }
    function saved(text) {
        if (window.MedicalDemoAccess?.active) window.MedicalDemoAccess.replaceAssignments(caseId, store.rows(caseId).map(person => person.id));
        draft = null; intent = null; edit.close(); confirm.close(); render();
        feedback.textContent = text; feedback.hidden = false;
    }
    add.addEventListener("click", () => openEdit());
    search.addEventListener("input", renderOptions);
    document.getElementById("assignment-save").addEventListener("click", () => {
        if (!canManage() || !draft || !edit.open) return;
        const removed = draft.removed();
        if (removed.length) { intent = { kind: "save" }; openConfirm("將解除：" + removed.map(person => person.name).join("、")); }
        else { draft.save(); saved("評估人員分配已更新。"); }
    });
    document.getElementById("assignment-confirm-save").addEventListener("click", () => {
        if (!canManage() || !intent || !confirm.open) return;
        if (intent.kind === "save") draft.save({ confirmRemoval: true });
        else store.remove(caseId, intent.id, { confirmed: true });
        saved("評估人員分配已更新。");
    });
    function bindDialog(dialog, cancel, ids) {
        ids.forEach(id => document.getElementById(id).addEventListener("click", cancel));
        dialog.addEventListener("cancel", event => { event.preventDefault(); cancel(); });
        dialog.addEventListener("click", event => {
            if (event.target !== dialog) return;
            const r = dialog.getBoundingClientRect();
            if (event.clientX < r.left || event.clientX > r.right || event.clientY < r.top || event.clientY > r.bottom) cancel();
        });
        dialog.addEventListener("close", () => {
            if (!document.querySelector("dialog[open]") && canManage() && !add.hidden) add.focus({ preventScroll: true });
        });
    }
    bindDialog(edit, cancelEdit, ["assignment-close", "assignment-cancel"]);
    bindDialog(confirm, cancelConfirm, ["assignment-confirm-close", "assignment-confirm-cancel"]);
    function sync() {
        if (!canManage()) {
            draft = null; intent = null; edit.close(); confirm.close(); feedback.hidden = true; render(); return;
        }
        if (store) { render(); return; }
        if (loading) return;
        loading = true;
        const script = document.createElement("script"); script.src = "js/case-assignment-demo-data.js?v=20261128-assignment1";
        script.onload = () => {
            loading = false;
            if (canManage()) {
                const data = window.createCaseAssignmentDemoData();
                if (window.MedicalDemoAccess?.active) Object.assign(data, window.MedicalDemoAccess.assignmentData());
                store = window.CaseAssignmentModel.createStore({ mode: "demo", getRole, ...data }); render();
            }
        };
        script.onerror = () => { loading = false; message.textContent = "目前無法載入評估人員資料。"; };
        document.head.append(script);
    }
    document.addEventListener("staff-authenticated", sync);
    document.addEventListener("staff-permissions-changed", sync);
    sync();
})();
