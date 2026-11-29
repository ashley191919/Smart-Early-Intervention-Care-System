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
    const relationshipLabels = Object.freeze({ FATHER: "父親", MOTHER: "母親", GRANDPARENT: "祖父母", RELATIVE: "其他親屬", GUARDIAN: "監護人", CAREGIVER: "照顧者", OTHER: "其他" });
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
        const mode = input?.contactMode ?? "new";
        if (!["new", "existing"].includes(mode)) errors.contactMode = "請選擇聯絡人模式。";
        for (const field of fields) {
            if (mode === "existing" && ["contactName", "relationship", "phone", "email"].includes(field)) { values[field] = ""; continue; }
            const absentOptional = ["address", "email"].includes(field) && input?.[field] == null;
            if (typeof input?.[field] !== "string" && !absentOptional) errors[field] = "請提供文字欄位。";
            values[field] = typeof input?.[field] === "string" ? input[field].trim() : "";
        }
        values.nationalId = values.nationalId.toUpperCase();
        values.phone = values.phone.replace(/[ -]/g, "").replace(/^\+886/, "0");
        for (const field of ["childName", "gender", "birthDate", "nationalId", "contactName", "relationship", "phone"])
            if (!values[field]) errors[field] = "此欄位為必填。";
        if (!own(genders, values.gender)) errors.gender = "請選擇有效性別。";
        if (!own(relationships, values.relationship)) errors.relationship = "請選擇有效關係。";
        const oldest = today.slice(0, 4) - 120 + today.slice(4);
        const minimumDate = validDate(oldest) ? oldest : oldest.slice(0, 8) + "28";
        for (const [field, max] of Object.entries({ childName: 100, contactName: 100, address: 300, email: 254 }))
            if (values[field].length > max) errors[field] = `此欄位最多 ${max} 字。`;
        if (!validDate(values.birthDate) || values.birthDate > today || values.birthDate < minimumDate) errors.birthDate = "請提供有效且非未來的出生日期。";
        if (!validNationalId(values.nationalId)) errors.nationalId = "請輸入有效的身分證字號。";
        if (!/^09\d{8}$/.test(values.phone)) errors.phone = "請輸入有效的手機號碼。";
        if (values.email && !validEmail(values.email)) errors.email = "請輸入有效的電子郵件地址。";
        if (mode === "existing") {
            for (const field of ["contactName", "relationship", "phone", "email"]) delete errors[field];
            const contact = input.existingPrimaryContact;
            if (!api.uuid(contact?.guardianId) || !Number.isInteger(contact?.revision) || contact.revision < 0 || contact.revision > 4294967295)
                errors.existingPrimaryContact = "請重新選擇並確認聯絡人。";
            if (!own(relationships, contact?.relationship)) errors.existingRelationship = "請選擇與本次兒童的關係。";
        }
        if (mode === "new" && input?.existingPrimaryContact != null || mode === "existing" && input?.primaryContact != null)
            errors.contactMode = "請擇一新增聯絡人或選用既有聯絡人。";
        return { valid: !Object.keys(errors).length, values, errors };
    }
    function createContractAdapter(options = {}) {
        // Fixed producer 5034b3dd; do not allow guessed aliases or alternate wire policies.
        if (Object.entries(options).some(([key, value]) => !["emptyAddress", "emptyEmail"].includes(key) || value !== null))
            fail(0, "CONTRACT_UNCONFIRMED");
        function request(input, today) {
            const result = validateForm(input, today);
            if (!result.valid) {
                const error = new api.MedicalApiError(400, "INVALID_INPUT");
                error.fields = result.errors; throw error;
            }
            const v = result.values;
            if (input.contactMode === "existing") return {
                childName: v.childName, sex: genders[v.gender], birthDate: v.birthDate, nationalId: v.nationalId, address: v.address || null,
                existingPrimaryContact: { guardianId: input.existingPrimaryContact.guardianId,
                    revision: input.existingPrimaryContact.revision, relationship: relationships[input.existingPrimaryContact.relationship] }
            };
            return { childName: v.childName, sex: genders[v.gender], birthDate: v.birthDate, nationalId: v.nationalId,
                address: v.address || null, primaryContact: { displayName: v.contactName, relationship: relationships[v.relationship], phone: v.phone, email: v.email || null } };
        }
        function created(value) {
            const mapped = detail(value, value?.caseId);
            if (value.caseStatus !== "NEW" || value.revision !== 0 || mapped.primaryContactState !== "provided") fail(0, "INVALID_RESPONSE");
            return Object.freeze({ caseId: value.caseId.toLowerCase() });
        }
        function childDto(value) {
            // MedicalApi still targets the older non-null address contract. Normalize only here.
            return api.caseDto(value && { ...value, address: value.address === null ? "" : value.address });
        }
        function detail(value, expectedId) {
            const dto = childDto(value);
            if (!api.uuid(expectedId) || dto.caseId !== expectedId) fail(0, "INVALID_RESPONSE");
            const base = cases.toViewModel(dto);
            const contact = value.primaryContact;
            // No legacy Demo lookup. Missing or malformed contact never destroys valid child data.
            const missing = { contactName: cases.missing, relationship: cases.missing, phone: cases.missing, email: cases.missing };
            if (contact == null) return Object.freeze({ ...base, ...missing, primaryContactState: own(value, "primaryContact") ? "none" : "omitted" });
            if (!api.uuid(contact?.guardianId) || contact?.isPrimaryContact !== true || contact?.linkStatus !== "ACTIVE" ||
                !Number.isInteger(contact?.revision) || contact.revision < 0 || contact.revision > 4294967295 ||
                typeof contact !== "object" || Array.isArray(contact) || !nonblank(contact.displayName) ||
                !own(relationshipLabels, contact.relationship) || !/^09\d{8}$/.test(contact.phone) ||
                contact.email != null && (typeof contact.email !== "string" ||
                    contact.email !== "" && !validEmail(contact.email)))
                return Object.freeze({ ...base, ...missing, primaryContactState: "invalid" });
            const chars = Array.from(contact.displayName.trim());
            const email = contact.email;
            return Object.freeze({ ...base,
                contactName: chars.length < 2 ? "○" : chars[0] + "○".repeat(Math.max(1, chars.length - 2)) + (chars.length > 2 ? chars.at(-1) : ""),
                relationship: relationshipLabels[contact.relationship],
                phone: contact.phone.slice(0, 4) + "***" + contact.phone.slice(-3),
                email: email ? email[0] + "***@" + email.split("@")[1] : cases.missing,
                guardianId: contact.guardianId, isPrimaryContact: contact.isPrimaryContact, linkStatus: contact.linkStatus,
                contactRevision: contact.revision, primaryContactState: "provided" });
        }
        return Object.freeze({ request, created, detail, listItem: childDto });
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
        const reads = api.createClient({ cookieFetch: async (...args) => {
            const response = await cookieFetch(...args);
            const values = await api.readJson(response);
            // Lists deliberately do not establish detail contact presence or absence.
            const normalized = Array.isArray(values) ? values.map(adapter.listItem) : values;
            return { ok: true, status: response.status, json: async () => normalized };
        } });
        return Object.freeze({
            async create(input, today) {
                const payload = adapter.request(input, today);
                const response = await cookieFetch("/api/cases", { method: "POST", credentials: "same-origin",
                    headers: { "Accept": "application/json", "Content-Type": "application/json" }, body: JSON.stringify(payload) });
                const value = await api.readJson(response);
                if (response.status !== 201) fail(0, "INVALID_RESPONSE");
                const result = adapter.created(value);
                const selected = payload.existingPrimaryContact;
                if (selected && (value.primaryContact.guardianId !== selected.guardianId ||
                    value.primaryContact.revision !== selected.revision || value.primaryContact.relationship !== selected.relationship))
                    fail(0, "INVALID_RESPONSE");
                let location;
                try { location = new URL(response.headers.get("Location"), origin); } catch { fail(0, "INVALID_RESPONSE"); }
                if (location.origin !== origin || location.search || location.hash || location.username || location.password ||
                    !location.pathname.endsWith("/api/cases/" + result.caseId)) fail(0, "INVALID_RESPONSE");
                return result;
            },
            async guardians(page = 1, pageSize = 20) {
                if (!Number.isInteger(page) || page < 1 || page > 100000 || !Number.isInteger(pageSize) || pageSize < 1 || pageSize > 100)
                    fail(400, "INVALID_PAGE");
                const values = await api.readJson(await cookieFetch(`/api/guardians?page=${page}&pageSize=${pageSize}`, { method: "GET" }));
                if (!Array.isArray(values) || values.length > pageSize || new Set(values.map(v => v?.guardianId)).size !== values.length)
                    fail(0, "INVALID_RESPONSE");
                return values.map(guardianDto);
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
                    if (actor.role !== "CASE_MANAGER" || !canCreate(actor)) fail(403, "FORBIDDEN");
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
                            error instanceof api.MedicalApiError ? errorMessage(error) : "目前無法連線至服務。",
                        fields: error.fields || {}, outcomeUnknown: uncertain };
                    return { ok: false, ...lastError };
                }
            }
        });
    }
    function guardianDto(value) {
        if (!value || !api.uuid(value.guardianId) || !nonblank(value.displayName) || value.displayName.length > 100 ||
            typeof value.phone !== "string" || !/^09\d{8}$/.test(value.phone) || !own(value, "email") ||
            value.email !== null && (typeof value.email !== "string" || value.email.length > 254 || !validEmail(value.email)) ||
            !Number.isInteger(value.revision) || value.revision < 0 || value.revision > 4294967295) fail(0, "INVALID_RESPONSE");
        return Object.freeze(Object.fromEntries(["guardianId", "displayName", "phone", "email", "revision"].map(key => [key, value[key]])));
    }
    function errorMessage(error) {
        const messages = {
            INVALID_PRIMARY_CONTACT: "請擇一新增聯絡人或選用已確認的既有聯絡人。",
            INVALID_RELATIONSHIP: "請選擇與本次兒童的關係。",
            GUARDIAN_NOT_FOUND: "找不到可選用的聯絡人，請重新查詢並選擇。",
            REVISION_CONFLICT: "聯絡資料已更新，請重新查詢並確認聯絡人後再送出。",
            CONTACT_ALREADY_EXISTS: "此聯絡人手機已存在，請確認是否要選用既有聯絡人。",
            DATA_CONFLICT: "資料發生衝突，請先查核資料後再操作。"
        };
        return messages[error.code] || error.message;
    }
    return Object.freeze({ guardianDto, errorMessage, validateForm, taipeiToday, createContractAdapter, createPreparationClient, createSubmission, detailHref });
});
