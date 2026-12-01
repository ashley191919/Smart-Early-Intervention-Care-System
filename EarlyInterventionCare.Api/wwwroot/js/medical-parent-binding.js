(function (root, factory) {
    "use strict";
    const binding = factory();
    if (typeof module === "object" && module.exports) module.exports = binding;
    else root.MedicalParentBinding = binding;
})(typeof window === "object" ? window : globalThis, function () {
    "use strict";
    // Presentation state only, NOT a wire DTO or an API adapter. No endpoint is agreed yet.
    // Future integration must map an authorized, case-scoped response here, and clear it
    // on session/scope changes. Never populate it from Guardian contacts or Demo storage.
    const errors = Object.freeze({
        401: "登入已逾時，請重新登入後再查詢。",
        403: "你沒有查看或產生此兒童綁定邀請碼的權限。",
        404: "無法取得此兒童的綁定資訊，請返回個案管理確認。",
        409: "綁定或邀請狀態已變更，請重新查詢後再操作。"
    });
    function availableCode(state, now = Date.now()) {
        const invite = state.invitation;
        if (state.source !== "api" || state.phase !== "ready" || state.authorized !== true ||
            !state.caseId || invite?.caseId !== state.caseId || invite.status !== "ACTIVE" ||
            typeof invite.code !== "string" || !invite.code.trim() || invite.code.length > 512 ||
            /\s|[\u0000-\u001f\u007f]/u.test(invite.code)) return null;
        if (invite.expiresAt != null && (!Number.isFinite(Date.parse(invite.expiresAt)) || Date.parse(invite.expiresAt) <= now)) return null;
        return invite.code;
    }
    function present(state = {}, now = Date.now()) {
        const result = { status: "暫時無法查詢", message: "目前無法產生或複製邀請碼。", code: null, expires: null, canGenerate: false };
        if (state.phase === "loading") return { ...result, status: "查詢中", message: "正在查詢此兒童的家長帳號綁定資訊…" };
        if (state.phase === "error") return { ...result, message: errors[state.errorStatus] || "暫時無法取得綁定資訊，請稍後再試。" };
        if (state.source !== "api" || state.phase !== "ready" || state.authorized !== true) return result;
        result.status = { BOUND: "已綁定", UNBOUND: "尚未綁定" }[state.bindingStatus] || result.status;
        result.code = availableCode(state, now);
        const invite = state.invitation;
        if (invite?.caseId === state.caseId && invite.expiresAt && Number.isFinite(Date.parse(invite.expiresAt))) {
            result.expires = new Date(invite.expiresAt).toLocaleString("zh-TW", { timeZone: "Asia/Taipei" });
        }
        result.message = result.code ? "請將邀請碼提供給此兒童的家長，登入家長端後完成綁定。" :
            invite?.caseId === state.caseId && (invite.status === "EXPIRED" || (invite.expiresAt && Date.parse(invite.expiresAt) <= now)) ?
                "邀請碼已過期，無法再用於綁定。" :
            invite?.caseId === state.caseId && invite.status === "ACTIVE" ?
                "目前無可顯示的邀請碼；若建立時僅提供一次，請使用當時取得的邀請碼。" : "尚未產生邀請碼。";
        // Generation/rotation stay disabled until the real transport and permission contract exist.
        return result;
    }
    async function copyCode(getState, clipboard, now = Date.now) {
        const code = availableCode(getState(), now());
        if (!code) return "目前沒有可複製的有效邀請碼。";
        if (!clipboard?.writeText) return "無法使用複製功能，請手動選取邀請碼複製。";
        try { await clipboard.writeText(code); return "邀請碼已複製。"; }
        catch { return "複製失敗，請手動選取邀請碼複製。"; }
    }
    function mount(container) {
        const doc = container.ownerDocument;
        const node = (tag, text, className) => {
            const element = doc.createElement(tag);
            if (text) element.textContent = text;
            if (className) element.className = className;
            return element;
        };
        const card = node("section", null, "panel parent-binding-panel");
        card.setAttribute("aria-label", "家長帳號綁定");
        const heading = node("div", null, "panel-heading");
        heading.append(node("h2", "家長帳號綁定"));
        const description = node("p", "產生孩子綁定邀請碼，提供家長登入家長端後綁定此兒童。", "parent-binding-description");
        const fields = node("dl", null, "detail-data-grid");
        const status = node("div"); status.append(node("dt", "綁定狀態"), node("dd", present().status));
        const invitation = node("div"); invitation.append(node("dt", "邀請碼"), node("dd", "目前無可顯示的邀請碼"));
        fields.append(status, invitation);
        const message = node("p", present().message, "parent-binding-feedback");
        message.setAttribute("role", "status");
        const actions = node("div", null, "parent-binding-actions");
        const generate = node("button", "產生邀請碼", "primary-button");
        const copy = node("button", "複製邀請碼", "contact-secondary-button");
        [generate, copy].forEach(button => { button.type = "button"; button.disabled = true; });
        actions.append(generate, copy);
        card.append(heading, description, fields, message, actions,
            node("p", "聯絡人資料不等於家長帳號綁定；同一家長綁定其他孩子時，每位孩子都須分別完成綁定。", "parent-binding-note"));
        container.append(card);
        return card;
    }
    return Object.freeze({ present, availableCode, copyCode, mount });
});
