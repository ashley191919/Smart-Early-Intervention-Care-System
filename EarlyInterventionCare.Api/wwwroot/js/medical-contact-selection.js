(function (root, factory) {
    const value = factory();
    if (typeof module === "object" && module.exports) module.exports = value;
    else root.MedicalContactSelection = value;
})(typeof window === "undefined" ? globalThis : window, function () {
    "use strict";
    function createStore({ canSelect = () => false, loadPage, onChange = () => {} } = {}) {
        let sequence = 0;
        let state = { mode: "new", phase: "idle", page: 1, pageSize: 20, rows: [], query: "", selected: null, relationship: "", error: "" };
        const snapshot = () => ({ ...state, rows: state.rows.map(r => ({ ...r })), selected: state.selected && { ...state.selected } });
        const publish = () => onChange(snapshot());
        const requireAccess = () => { if (!canSelect()) throw new Error("CONTACT_SELECTION_DENIED"); };
        return Object.freeze({
            snapshot,
            mode(mode) {
                requireAccess();
                if (!["new", "existing"].includes(mode)) throw new Error("INVALID_CONTACT_MODE");
                sequence++; state = { ...state, mode, relationship: "", error: "", phase: "idle", rows: [], query: "" }; publish();
            },
            async load(page = 1) {
                requireAccess();
                if (!Number.isInteger(page) || page < 1 || page > 100000 || typeof loadPage !== "function") throw new Error("CONTACT_SELECTION_UNAVAILABLE");
                const current = ++sequence;
                state = { ...state, phase: "loading", rows: [], query: "", error: "" }; publish();
                try {
                    const rows = await loadPage(page, state.pageSize);
                    if (current !== sequence) return;
                    requireAccess();
                    if (!Array.isArray(rows) || rows.length > state.pageSize) throw new Error("INVALID_RESPONSE");
                    state = { ...state, page, rows, phase: "ready" }; publish();
                } catch (error) {
                    if (current !== sequence) return;
                    const messages = {
                        401: "登入狀態已失效，請重新登入。",
                        403: "您無法查詢既有聯絡人。",
                        404: "目前無法查詢既有聯絡人。",
                        409: "聯絡資料已更新，請重新查詢並選擇。"
                    };
                    state = { ...state, phase: "error", rows: [], selected: null, relationship: "",
                        error: messages[error?.status] || "無法讀取聯絡人清單，請重新查詢。" }; publish();
                }
            },
            search(query) { requireAccess(); state.query = String(query).trim(); publish(); },
            visible() {
                if (!canSelect()) return [];
                const query = state.query.toLocaleLowerCase();
                return state.rows.filter(r => r.displayName.toLocaleLowerCase().includes(query) || r.phone.includes(query)).map(r => ({ ...r }));
            },
            choose(id) {
                requireAccess();
                const row = state.phase === "ready" && state.rows.find(r => r.guardianId === id);
                if (!row) throw new Error("CONTACT_NOT_IN_CURRENT_PAGE");
                state = { ...state, selected: { ...row }, relationship: "", error: "" }; publish();
            },
            relationship(value) { requireAccess(); state.relationship = value; publish(); },
            invalidate() { sequence++; state = { ...state, selected: null, relationship: "", rows: [], phase: "idle", error: "請重新查詢並確認聯絡人。" }; publish(); },
            input() {
                requireAccess();
                if (state.mode === "new") return { contactMode: "new" };
                return { contactMode: "existing", existingPrimaryContact: state.selected && {
                    guardianId: state.selected.guardianId, revision: state.selected.revision, relationship: state.relationship
                } };
            }
        });
    }
    return Object.freeze({ createStore });
});
