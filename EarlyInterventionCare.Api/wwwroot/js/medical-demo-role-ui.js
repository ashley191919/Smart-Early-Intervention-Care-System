(() => {
    "use strict";
    // Only the isolated Node preview host injects this element. Product HTML never activates this module.
    const input = document.getElementById("medical-role-fixture");
    if (!input || !window.MedicalDemoCapabilities) return;
    let fixture;
    try { fixture = JSON.parse(input.textContent); } catch { return; }
    const params = new URLSearchParams(location.search);
    const responsePage = location.pathname.endsWith("/response-detail.html");
    const api = window.MedicalCaseMode?.mode === "api" || window.MedicalCaseMode?.invalid ||
        window.MedicalApiConfig?.caseSource === "api" || params.getAll("source").some(s => !responsePage || !["local-demo", "medical-demo"].includes(s)) ||
        params.getAll("caseId").some(id => /^[0-9a-f-]{36}$/i.test(id));
    if (api || fixture.isolation !== "medical-role-preview-v1") return;
    const context = window.MedicalDemoCapabilities.createContext({ ...fixture, isolated: true, mode: "demo" });
    const detailHref = id => {
        if (!context.can("case.read", id)) return null;
        const page = id === "DEMO-001" ? "case-detail.html" : "case-detail-empty.html";
        return page + "?" + new URLSearchParams({ previewActor: fixture.key, previewCase: id });
    };
    const access = Object.freeze({ ...context, caseId: fixture.caseId, key: fixture.key, detailHref });
    Object.defineProperty(window, "MedicalDemoAccess", { value: access, writable: false, configurable: false });
    document.documentElement.dataset.medicalRolePreview = "active";
    const node = (tag, text, className) => {
        const el = document.createElement(tag); if (text !== undefined) el.textContent = text;
        if (className) el.className = className; return el;
    };
    function unavailable() {
        document.querySelectorAll("dialog").forEach(el => el.remove());
        const main = document.getElementById("main-content");
        if (main) {
            const card = node("section", undefined, "panel");
            card.append(node("h1", "無法存取此頁面"), node("p", "請返回可存取的個案清單。"));
            const back = node("a", "返回個案管理", "primary-button");
            back.href = "cases.html?" + new URLSearchParams({ previewActor: fixture.key }); card.append(back);
            main.replaceChildren(card);
        }
    }
    const page = location.pathname.split("/").pop();
    const pageCapability = { "cases.html": "case.list", "case-create.html": "case.create", "case-edit.html": "case.edit",
        "case-detail.html": "case.read", "case-detail-empty.html": "case.read", "response-detail.html": "questionnaire.result",
        "staff-dashboard.html": "dashboard", "form-assign.html": "questionnaire.assign" }[page];
    if (!pageCapability || !access.can(pageCapability, fixture.caseId)) unavailable();
    // Do not initialize record editors or expose hidden tracking/assignment contents to evaluators.
    for (const [name, capability, dialogs] of [
        ["tracking", "tracking.read", ["contact-modal", "appointment-modal", "appointment-cancel-modal", "case-todo-modal", "case-todo-confirm-modal", "contact-follow-up-modal"]],
        ["assignments", "assignment.read", ["assignment-modal", "assignment-confirm-modal"]]
    ]) if (!access.can(capability, fixture.caseId)) {
        document.getElementById("detail-tab-" + name)?.remove(); document.getElementById("detail-panel-" + name)?.remove();
        dialogs.forEach(id => document.getElementById(id)?.remove());
    }
    // Other list fixtures have only the existing summary fields; never borrow another child's details.
    if (["case-detail.html", "case-detail-empty.html"].includes(page) && access.owns(fixture.caseId) && !["DEMO-001", "DEMO-024"].includes(fixture.caseId)) {
        const record = access.list().find(row => row.id === fixture.caseId);
        const identity = document.querySelector(".detail-identity");
        if (identity) { identity.replaceChildren(node("strong", record.name), node("span", "個案編號：" + record.id)); }
        const basic = document.getElementById("detail-panel-basic");
        const panel = node("section", undefined, "panel"), grid = node("dl", undefined, "detail-data-grid");
        [["姓名", record.name], ["個案編號", record.id], ["主要聯絡人", record.contactName], ["性別", "未提供"], ["出生日期", "未提供"], ["地址", "未提供"]].forEach(([k,v]) => {
            const group = node("div"); group.append(node("dt", k), node("dd", v)); grid.append(group);
        });
        panel.append(node("h2", "個案基本資料"), grid); basic?.replaceChildren(panel);
        const tracking = document.getElementById("detail-panel-tracking");
        tracking?.replaceChildren(node("p", "目前沒有追蹤紀錄。", "panel"));
        document.querySelectorAll(".detail-summary-card").forEach((card, index) => {
            const values = [({ "in-progress": "進行中", "pending-contact": "待聯繫", completed: "已完成" })[record.status], "0 / 0", record.updatedAt];
            card.querySelector("strong").textContent = values[index]; card.querySelector("small").textContent = "";
        });
    }
    document.querySelectorAll("#detail-panel-assignments[data-case-id]").forEach(el => { el.dataset.caseId = fixture.caseId; });
    const selectors = [
        ['a[href*="case-create.html"],#case-create-form,#create-case-submit', "case.create"],
        ['a[href*="case-edit.html"],#case-edit-form,#edit-case-submit', "case.edit"],
        ['a[href*="form-assign.html"]', "questionnaire.assign"],
        ['a.nav-item[href*="staff-dashboard.html"],#staff-notification-toggle', "dashboard"],
        ['#add-contact-record,#contact-form,#contact-modal', "contact.create"],
        ['#add-appointment,#edit-appointment,#cancel-appointment,#appointment-form,#appointment-modal,#appointment-cancel-modal', "appointment.write"],
        ['#case-todo-add,#case-todo-form,#case-todo-modal,#case-todo-confirm-modal,#contact-follow-up-modal', "todo.write"],
        ['#assignment-add,.assignment-remove,#assignment-modal,#assignment-confirm-modal', "assignment.manage"],
        ['#status,[data-staff-permission="case.status.update"]', "case.status"],
        ['.response-export button', "questionnaire.download"]
    ];
    const relevant = el => selectors.find(([selector]) => el.closest?.(selector));
    function applyEntries(root = document) {
        for (const [selector, capability] of selectors) {
            const values = [...root.querySelectorAll(selector)];
            if (root.matches?.(selector)) values.unshift(root);
            for (const control of values) if (!access.can(capability, fixture.caseId)) {
                control.hidden = true; control.setAttribute("aria-disabled", "true");
                if ("disabled" in control) control.disabled = true;
            }
        }
        const links = [...root.querySelectorAll("a[href]")]; if (root.matches?.("a[href]")) links.push(root);
        for (const a of links) {
            const url = new URL(a.href, location.href);
            if (url.origin !== location.origin || !url.pathname.endsWith(".html") || /\/(parent|teacher|staff-login)/.test(url.pathname) || url.searchParams.get("source") === "api") continue;
            url.searchParams.set("previewActor", fixture.key); a.href = url.href;
        }
    }
    for (const name of ["click", "submit", "change", "keydown"]) document.addEventListener(name, event => {
        const pair = relevant(event.target);
        if (pair && !access.can(pair[1], fixture.caseId)) { event.preventDefault(); event.stopImmediatePropagation(); }
    }, true);
    applyEntries();
    const brand = document.querySelector("a.brand");
    if (brand) brand.href = "cases.html?" + new URLSearchParams({ previewActor: fixture.key });
    const observer = new MutationObserver(records => records.forEach(record => record.addedNodes.forEach(el => {
        if (el.nodeType === 1) applyEntries(el);
    })));
    observer.observe(document.body, { childList: true, subtree: true });
    const actor = access.actor;
    const label = document.querySelector("#staff-user-toggle .staff-details");
    if (label) { label.replaceChildren(node("strong", actor?.name || "無法確認身分"), node("small", actor?.profession || "")); }
    document.getElementById("staff-user-toggle")?.setAttribute("aria-label", "開啟使用者選單：" + (actor?.name || "無法確認身分"));
    document.querySelectorAll(".detail-demo-note,.medical-demo-label").forEach(el => { el.hidden = true; });
    document.addEventListener("DOMContentLoaded", () => {
        const target = document.getElementById("detail-panel-forms");
        if (!target || !access.can("questionnaire.progress", fixture.caseId)) return;
        const data = window.SharedDemo?.tasks().filter(t => t.caseId === fixture.caseId) || [];
        const panel = node("section", undefined, "panel"), heading = node("div", undefined, "panel-heading");
        heading.append(node("h2", "表單紀錄")); panel.append(heading);
        if (!data.length) panel.append(node("p", "目前尚未指派任何表單"));
        for (const task of data) {
            const row = node("article", undefined, "role-questionnaire-row");
            row.append(node("strong", task.name), node("span", task.role === "teacher" ? "教師 · 已提交" : "家長 · 已提交"));
            const a = node("a", "查看原始答案 →", "text-button");
            a.href = "response-detail.html?" + new URLSearchParams({ previewActor: fixture.key, taskId: task.id, caseId: task.caseId, source: "medical-demo" });
            row.append(a); panel.append(row);
        }
        target.replaceChildren(panel);
        const progress = document.querySelector(".detail-summary-card:nth-child(2)");
        if (progress) { progress.querySelector("strong").textContent = data.length + " / " + data.length; progress.querySelector("small").textContent = "已完成 " + data.length + " 份"; }
        const trackingProgress = document.querySelector(".detail-tracking-summary-grid > div:last-child dd");
        if (trackingProgress) trackingProgress.textContent = data.length + " / " + data.length + " 已完成";
        if (location.hash === "#shared-tasks") document.getElementById("detail-tab-forms")?.click();
    });
})();
