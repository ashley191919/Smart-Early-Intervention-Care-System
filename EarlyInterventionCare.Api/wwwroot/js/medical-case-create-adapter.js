// UC-02 preparation only. No page loads this module and no default HTTP transport is provided.
(function (root, factory) {
    const commonJs = typeof module === "object" && module.exports;
    const value = factory(commonJs ? require("./medical-api.js") : root.MedicalApi,
        commonJs ? require("./medical-case-model.js") : root.MedicalCases);
    if (commonJs) module.exports = value;
    else root.MedicalCaseCreateDraft = value;
})(typeof window === "undefined" ? globalThis : window, function (api, cases) {
    "use strict";
    const genders = Object.freeze({ male: "MALE", female: "FEMALE", unspecified: "UNKNOWN" });
    const relationships = Object.freeze({ father: "FATHER", mother: "MOTHER", grandparent: "GRANDPARENT", relative: "RELATIVE", other: "OTHER" });
    const relationshipLabels = Object.freeze({ FATHER: "父親", MOTHER: "母親", GRANDPARENT: "祖父母", RELATIVE: "其他親屬", OTHER: "其他" });
    const fields = Object.freeze(["childName", "gender", "birthDate", "nationalId", "address", "contactName", "relationship", "phone", "email"]);
    const own = (object, key) => Object.hasOwn(object, key);
    const nonblank = value => typeof value === "string" && value.trim().length > 0;
    const fail = (status, code) => { throw new api.MedicalApiError(status, code); };
    function validDate(value) {
        return typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value) && !value.startsWith("0000") &&
            Number.isFinite(Date.parse(value + "T00:00:00Z")) && new Date(value + "T00:00:00Z").toISOString().slice(0, 10) === value;
    }
    function taipeiToday(now = new Date()) {
        const parts = new Intl.DateTimeFormat("en", { timeZone: "Asia/Taipei", year: "numeric", month: "2-digit", day: "2-digit" }).formatToParts(now);
        const part = type => parts.find(value => value.type === type).value;
        return `${part("year")}-${part("month")}-${part("day")}`;
    }
    function validNationalId(value) {
        if (!/^[A-Z][12]\d{8}$/.test(value)) return false;
        const letter = "ABCDEFGHJKLMNPQRSTUVXYWZIO".indexOf(value[0]) + 10;
        const digits = [Math.floor(letter / 10), letter % 10, ...value.slice(1)].map(Number);
        return digits.reduce((sum, digit, index) => sum + digit * [1, 9, 8, 7, 6, 5, 4, 3, 2, 1, 1][index], 0) % 10 === 0;
    }
    // Mirrors the HTML email input's basic syntax; backend validation remains authoritative.
    const validEmail = value => /^[a-zA-Z0-9.!#$%&'*+\/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?)*$/.test(value);
    function validateForm(input, today = taipeiToday()) {
        if (!validDate(today)) fail(0, "INVALID_CONFIGURATION");
        const values = {}, errors = {};
        for (const field of fields) {
            const absentOptional = ["address", "email"].includes(field) && input?.[field] == null;
            if (typeof input?.[field] !== "string" && !absentOptional) errors[field] = "請提供文字欄位。";
            values[field] = typeof input?.[field] === "string" ? input[field].trim() : "";
        }
        values.nationalId = values.nationalId.toUpperCase();
        values.phone = values.phone.replace(/[^0-9]/g, "");
        for (const field of ["childName", "gender", "birthDate", "nationalId", "contactName", "relationship", "phone"])
            if (!values[field]) errors[field] = "此欄位為必填。";
        if (!own(genders, values.gender)) errors.gender = "請選擇有效性別。";
        if (!own(relationships, values.relationship)) errors.relationship = "請選擇有效關係。";
        if (!validDate(values.birthDate) || values.birthDate > today) errors.birthDate = "請提供有效且非未來的出生日期。";
        if (!validNationalId(values.nationalId)) errors.nationalId = "請輸入有效的身分證字號。";
        if (!/^09\d{8}$/.test(values.phone)) errors.phone = "請輸入有效的手機號碼。";
        if (values.email && !validEmail(values.email)) errors.email = "請輸入有效的電子郵件地址。";
        return { valid: !Object.keys(errors).length, values, errors };
    }
    function createContractAdapter({ emptyAddress, emptyEmail, createdIdField = "caseId",
        contactFields = {} } = {}) {
        // Both null and empty string are candidates, not a silently selected production contract.
        if (![null, ""].includes(emptyAddress) || ![null, ""].includes(emptyEmail)) fail(0, "CONTRACT_UNCONFIRMED");
        const names = Object.freeze({ container: "primaryContact", name: "displayName", relationship: "relationship", phone: "phone", email: "email", ...contactFields });
        if (![createdIdField, ...Object.values(names)].every(name => typeof name === "string" && /^[a-zA-Z][a-zA-Z0-9]*$/.test(name))) fail(0, "INVALID_CONFIGURATION");
        function request(input, today) {
            const result = validateForm(input, today);
            if (!result.valid) {
                const error = new api.MedicalApiError(400, "INVALID_INPUT");
                error.fields = result.errors; throw error;
            }
            const v = result.values;
            return { childName: v.childName, sex: genders[v.gender], birthDate: v.birthDate, nationalId: v.nationalId,
                address: v.address || emptyAddress, contactName: v.contactName, relationship: relationships[v.relationship], phone: v.phone, email: v.email || emptyEmail };
        }
        function created(value) {
            if (!value || !api.uuid(value[createdIdField])) fail(0, "INVALID_RESPONSE");
            return Object.freeze({ caseId: value[createdIdField].toLowerCase() });
        }
        function detail(value, expectedId) {
            const dto = api.caseDto(value);
            if (!api.uuid(expectedId) || dto.caseId !== expectedId) fail(0, "INVALID_RESPONSE");
            const base = cases.toViewModel(dto);
            const contact = value[names.container];
            // No legacy Demo lookup. Missing or malformed contact never destroys valid child data.
            const missing = { contactName: cases.missing, relationship: cases.missing, phone: cases.missing, email: cases.missing };
            if (contact == null) return Object.freeze({ ...base, ...missing, primaryContactState: "none" });
            if (typeof contact !== "object" || Array.isArray(contact) || !nonblank(contact[names.name]) ||
                !own(relationshipLabels, contact[names.relationship]) || !/^09\d{8}$/.test(contact[names.phone]) ||
                contact[names.email] != null && (typeof contact[names.email] !== "string" ||
                    contact[names.email] !== "" && !validEmail(contact[names.email])))
                return Object.freeze({ ...base, ...missing, primaryContactState: "invalid" });
            const chars = Array.from(contact[names.name].trim());
            const email = contact[names.email];
            return Object.freeze({ ...base,
                contactName: chars.length < 2 ? "○" : chars[0] + "○".repeat(Math.max(1, chars.length - 2)) + (chars.length > 2 ? chars.at(-1) : ""),
                relationship: relationshipLabels[contact[names.relationship]],
                phone: contact[names.phone].slice(0, 4) + "***" + contact[names.phone].slice(-3),
                email: email ? email[0] + "***@" + email.split("@")[1] : cases.missing,
                primaryContactState: "provided" });
        }
        return Object.freeze({ request, created, detail });
    }
    function detailHref(caseId) {
        if (!api.uuid(caseId)) fail(0, "INVALID_RESPONSE");
        return "case-detail.html?source=api&caseId=" + encodeURIComponent(caseId);
    }
    function createPreparationClient({ cookieFetch, adapter, origin, source } = {}) {
        // Explicit dependency injection only; never default to window.fetch or an active StaffAuth.
        if (source !== "api") fail(0, "API_MODE_REQUIRED");
        if (typeof cookieFetch !== "function" || !adapter) fail(0, "CONTRACT_UNCONFIRMED");
        let url;
        try { url = new URL(origin); } catch { fail(0, "API_ORIGIN_NOT_APPROVED"); }
        if (url.protocol !== "https:" || url.origin !== origin) fail(0, "API_ORIGIN_NOT_APPROVED");
        const reads = api.createClient({ cookieFetch });
        return Object.freeze({
            async create(input, today) {
                const payload = adapter.request(input, today);
                const response = await cookieFetch("/api/cases", { method: "POST", credentials: "same-origin",
                    headers: { "Accept": "application/json", "Content-Type": "application/json" }, body: JSON.stringify(payload) });
                const value = await api.readJson(response);
                if (response.status !== 201) fail(0, "INVALID_RESPONSE");
                return adapter.created(value);
            },
            async detail(caseId) {
                if (!api.uuid(caseId)) fail(400, "INVALID_INPUT");
                return adapter.detail(await api.readJson(await cookieFetch(`/api/cases/${caseId}`, { method: "GET" })), caseId);
            },
            list: (page = 1, pageSize = 20) => reads.cases(page, pageSize)
        });
    }
    function createSubmission({ client, getSession, canCreate = () => false, navigate, today = taipeiToday } = {}) {
        if (!client || typeof getSession !== "function" || typeof navigate !== "function" || typeof canCreate !== "function" || typeof today !== "function") fail(0, "INVALID_CONFIGURATION");
        let phase = "idle", lastError = null;
        return Object.freeze({
            snapshot: () => ({ phase, error: lastError }),
            async submit(input) {
                if (["submitting", "created", "uncertain"].includes(phase))
                    return { ok: false, code: "DUPLICATE_SUBMISSION" };
                let dispatched = false;
                try {
                    const actor = getSession();
                    if (!api.uuid(actor?.userId) || !["CASE_MANAGER", "MEDICAL_STAFF"].includes(actor?.role)) fail(401, "SESSION_REQUIRED");
                    if (!canCreate(actor)) fail(403, "FORBIDDEN");
                    const day = today();
                    const validation = validateForm(input, day);
                    if (!validation.valid) {
                        const error = new api.MedicalApiError(400, "INVALID_INPUT"); error.fields = validation.errors; throw error;
                    }
                    phase = "submitting"; lastError = null; dispatched = true;
                    const result = await client.create(input, day);
                    const href = detailHref(result.caseId);
                    const current = getSession();
                    if (current?.userId !== actor.userId || current?.role !== actor.role || !canCreate(current)) fail(401, "SESSION_CHANGED");
                    phase = "created";
                    navigate(href);
                    return { ok: true, caseId: result.caseId, href };
                } catch (error) {
                    const uncertain = dispatched && (!error.status || error.status >= 500 || error.code === "SESSION_CHANGED");
                    phase = uncertain ? "uncertain" : "error";
                    lastError = { status: error instanceof api.MedicalApiError ? error.status : 0,
                        code: error instanceof api.MedicalApiError ? error.code : "NETWORK_ERROR",
                        message: uncertain ? "無法確認新增結果，請先重新查詢，勿重複送出。" :
                            error instanceof api.MedicalApiError ? error.message : "目前無法連線至服務。",
                        fields: error.fields || {}, outcomeUnknown: uncertain };
                    return { ok: false, ...lastError };
                }
            }
        });
    }
    return Object.freeze({ validateForm, taipeiToday, createContractAdapter, createPreparationClient, createSubmission, detailHref });
});
