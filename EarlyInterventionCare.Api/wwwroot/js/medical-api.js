// Adapted selectively from the isolated v5.3 consumer. Authentication remains owned by StaffAuth.
(function (root, factory) {
    const api = factory();
    if (typeof module === "object" && module.exports) module.exports = api;
    else root.MedicalApi = api;
})(typeof window === "undefined" ? globalThis : window, function () {
    "use strict";
    const messages = {
        400: "請確認輸入資料。", 401: "登入狀態已失效，請重新登入。",
        403: "您無法存取此項資料或操作。", 404: "找不到可存取的資料。",
        409: "資料狀態已更新，請重新載入。", 429: "操作過於頻繁，請稍後再試。",
        503: "服務暫時無法使用，請稍後重試。"
    };
    class MedicalApiError extends Error {
        constructor(status, code) {
            super(messages[status] || (code === "API_ORIGIN_NOT_APPROVED" ? "API 連線設定尚未通過安全確認。" :
                code === "REQUEST_TIMEOUT" ? "連線逾時，請稍後重試。" :
                code === "INVALID_RESPONSE" ? "服務回應格式異常，請稍後重試。" : "目前無法連線至服務。"));
            this.name = "MedicalApiError"; this.status = status; this.code = code;
        }
    }
    const invalid = () => { throw new MedicalApiError(0, "INVALID_RESPONSE"); };
    const uuid = value => typeof value === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(value);
    // CaseGuardianService.ListAsync at producer d268b7d rejects pages above this limit.
    const casePageLimit = 100000;
    const text = value => typeof value === "string" && value.trim().length > 0;
    const caseStatuses = new Set(["NEW", "TO_CONTACT", "APPOINTED", "WAITING_FORM", "FORM_COMPLETED", "COMPLETED"]);
    const taskStatuses = new Set(["PENDING", "IN_PROGRESS", "SUBMITTED", "CANCELLED"]);
    const birthDate = value => typeof value === "string" && /^[0-9]{4}-[0-9]{2}-[0-9]{2}$/.test(value) &&
        value.slice(0, 4) !== "0000" && Number.isFinite(Date.parse(value + "T00:00:00Z")) &&
        new Date(value + "T00:00:00Z").toISOString().slice(0, 10) === value;
    const caseTime = value => typeof value === "string" &&
        /^\d{4}-\d{2}-\d{2}T(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(value) &&
        birthDate(value.slice(0, 10)) && Number.isFinite(Date.parse(value));
    function maskName(value) {
        const chars = Array.from(value.trim());
        return chars.length < 2 ? "○" : chars.length === 2 ? chars[0] + "○" :
            chars[0] + "○".repeat(chars.length - 2) + chars[chars.length - 1];
    }
    function maskNationalId(value) {
        if (value == null || !value.trim() || value === "未提供") return "未提供";
        if (/^[A-Z]\*{7}\d{2}$/.test(value) || /^\*+$/.test(value)) return value;
        return /^[A-Z]\d{9}$/.test(value) || /^[A-Z]\d{2}\*{7}$/.test(value) ? value.slice(0, 3) + "*******" : "已遮罩";
    }
    function maskAddress(value) {
        if (value == null || !value.trim() || value === "未提供") return "未提供";
        return /^(?:(?:臺北市|台北市|新北市|桃園市|臺中市|台中市|臺南市|台南市|高雄市|基隆市|新竹市|嘉義市|新竹縣|苗栗縣|彰化縣|南投縣|雲林縣|嘉義縣|屏東縣|宜蘭縣|花蓮縣|臺東縣|台東縣|澎湖縣|金門縣|連江縣))?\*{8}$/.test(value) ? value : "已遮罩";
    }
    function caseDto(value) {
        if (!value || !uuid(value.caseId) || !text(value.caseCode) || !text(value.childName) ||
            !birthDate(value.birthDate) || !["MALE", "FEMALE", "UNKNOWN"].includes(value.sex) ||
            (value.nationalId != null && typeof value.nationalId !== "string") ||
            (value.address != null && typeof value.address !== "string") ||
            !caseStatuses.has(value.caseStatus) || !Number.isInteger(value.revision) || value.revision < 0 || value.revision > 4294967295 ||
            !caseTime(value.createdAtUtc) || !caseTime(value.updatedAtUtc)) invalid();
        // Sensitive fields can be null or omitted on ordinary reads; retain the masked contact summary.
        return { caseId: value.caseId, caseCode: value.caseCode, childName: maskName(value.childName),
            birthDate: value.birthDate, sex: value.sex, nationalId: maskNationalId(value.nationalId), address: maskAddress(value.address),
            caseStatus: value.caseStatus, revision: value.revision, createdAtUtc: value.createdAtUtc, updatedAtUtc: value.updatedAtUtc, ...(Object.hasOwn(value,"primaryContact") ? {primaryContact:value.primaryContact} : {}) };
    }
    function taskDto(value, caseId) {
        if (!value || !uuid(caseId) || !uuid(value.taskId) || value.caseId !== caseId || !uuid(value.questionnaireId) ||
            !uuid(value.questionnaireVersionId) || !text(value.questionnaireTitle) || !text(value.versionNumber) ||
            !["PARENT", "TEACHER"].includes(value.respondentRole) || !Number.isSafeInteger(value.assignmentRound) ||
            value.assignmentRound < 1 || value.assignmentRound > 4294967295 || typeof value.isRequired !== "boolean" || !taskStatuses.has(value.taskStatus) ||
            !caseTime(value.createdAtUtc) || !caseTime(value.updatedAtUtc) ||
            (value.submittedAtUtc !== null && !caseTime(value.submittedAtUtc)) ||
            (value.taskStatus === "SUBMITTED" && !caseTime(value.submittedAtUtc)) ||
            (value.taskStatus !== "SUBMITTED" && value.submittedAtUtc !== null)) invalid();
        const cancellation={cancelledAtUtc:value.cancelledAtUtc??null,cancelledByUserId:value.cancelledByUserId??null,cancellationReason:value.cancellationReason??null};
        if(Object.values(cancellation).some(v=>v!==null)&&(value.taskStatus!=='CANCELLED'||!caseTime(cancellation.cancelledAtUtc)||!uuid(cancellation.cancelledByUserId)||!text(cancellation.cancellationReason)||cancellation.cancellationReason.length>500))invalid();
        const { taskId, questionnaireId, questionnaireVersionId, questionnaireTitle, versionNumber,
            respondentRole, assignmentRound, isRequired, taskStatus, createdAtUtc, updatedAtUtc, submittedAtUtc } = value;
        return { taskId, caseId, questionnaireId, questionnaireVersionId, questionnaireTitle, versionNumber,
            respondentRole, assignmentRound, isRequired, taskStatus, createdAtUtc, updatedAtUtc, submittedAtUtc, ...cancellation };
    }
    function currentRoundDto(value) {
        if(!value || !(value.assignmentRound===null||Number.isInteger(value.assignmentRound)&&value.assignmentRound>=1&&value.assignmentRound<=2147483647)||
            !(value.assignmentsConfirmedAtUtc===null||caseTime(value.assignmentsConfirmedAtUtc))||!Number.isInteger(value.revision)||value.revision<0||value.revision>4294967295||
            !caseStatuses.has(value.caseStatus)||!Number.isInteger(value.requiredTaskCount)||value.requiredTaskCount<0||!Number.isInteger(value.requiredSubmittedCount)||value.requiredSubmittedCount<0||value.requiredSubmittedCount>value.requiredTaskCount||
            typeof value.allRequiredSubmitted!=='boolean'||value.allRequiredSubmitted&&(!value.assignmentsConfirmedAtUtc||value.requiredTaskCount===0||value.requiredSubmittedCount!==value.requiredTaskCount))invalid();
        return Object.fromEntries(['assignmentRound','assignmentsConfirmedAtUtc','revision','caseStatus','requiredTaskCount','requiredSubmittedCount','allRequiredSubmitted'].map(k=>[k,value[k]]));
    }
    function completionDto(value, caseId) {
        const counts = ["totalTaskCount", "requiredTaskCount", "requiredSubmittedCount", "requiredPendingCount", "requiredInProgressCount"];
        if (!value || !uuid(caseId) || value.caseId !== caseId || typeof value.allRequiredSubmitted !== "boolean" ||
            counts.some(key => !Number.isInteger(value[key]) || value[key] < 0 || value[key] > 2147483647)) invalid();
        // Do not derive rounds, cancellation denominators, ratios or clinical completion here.
        const result=Object.fromEntries(["caseId", ...counts, "allRequiredSubmitted"].map(key => [key, value[key]]));
        if(Object.hasOwn(value,'currentRound'))result.currentRound=value.currentRound===null?null:currentRoundDto(value.currentRound);
        return result;
    }
    async function readJson(response) {
        let data = null;
        try { data = await response.json(); } catch { /* Empty/HTML failures must retain their HTTP status. */ }
        if (!response.ok) {
            const code = typeof data?.code === "string" && /^[A-Z][A-Z0-9_]{0,63}$/.test(data.code) ? data.code : "HTTP_ERROR";
            throw new MedicalApiError(response.status, code);
        }
        if (response.status !== 204 && data === null) invalid();
        return data;
    }
    function staffPagePath(page, config = {}, search = "") {
        // Carry only the source marker across authentication boundaries, never arbitrary
        // return URLs, Case identifiers or credential-bearing query parameters.
        if (!["/staff-login.html", "/staff-dashboard.html"].includes(page))
            throw new MedicalApiError(400, "INVALID_NAVIGATION");
        const params = new URL(search || "", "https://navigation.invalid/").searchParams;
        const apiMode = config.caseSource === "api" || params.has("source") ||
            params.has("caseId") && !params.get("caseId")?.startsWith("DEMO-");
        return page + (apiMode ? "?source=api" : "");
    }
    function createTransport({ apiBaseUrl = "", timeoutMs = 15000,
        origin = globalThis.location?.origin || globalThis.window?.location?.origin,
        fetchImpl = (...args) => globalThis.fetch(...args) } = {}) {
        let base;
        try {
            const site = new URL(origin);
            base = new URL(apiBaseUrl || "/", site.origin);
            if (!["https:", "http:"].includes(site.protocol) || base.origin !== site.origin ||
                base.username || base.password || base.search || base.hash || /[%\\]/.test(base.pathname) || base.pathname.includes("//")) throw new Error();
        } catch { throw new MedicalApiError(0, "API_ORIGIN_NOT_APPROVED"); }
        if (!Number.isFinite(timeoutMs) || timeoutMs < 1 || timeoutMs > 120000)
            throw new MedicalApiError(0, "INVALID_CONFIGURATION");
        const prefix = base.pathname.replace(/\/$/, "");
        function resolve(path) {
            // Fixed API paths only; no redirects, encoded traversal, Demo, or credential-bearing URLs.
            if (typeof path !== "string" || !path.startsWith("/api/") || /[#\\]/.test(path) || /%/.test(path.split("?")[0]) ||
                /^\/api\/medical-demo(?:\/|\?|$)/.test(path) || path.split("?")[0].split("/").some(p => p === "." || p === ".."))
                throw new MedicalApiError(0, "API_ORIGIN_NOT_APPROVED");
            return prefix + path;
        }
        async function fetchApi(path, options = {}) {
            const url = resolve(path); // Reject before sending credentials or looking up CSRF.
            const controller = new AbortController();
            const abort = () => controller.abort();
            options.signal?.addEventListener("abort", abort, { once: true });
            if (options.signal?.aborted) abort();
            let timedOut = false;
            const timer = setTimeout(() => { timedOut = true; controller.abort(); }, timeoutMs);
            try {
                const headers = new Headers(options.headers || {});
                headers.set("Accept", "application/json");
                return await fetchImpl(url, { ...options, headers, credentials: "same-origin",
                    cache: "no-store", redirect: "error", signal: controller.signal });
            } catch (error) {
                if (options.signal?.aborted) throw new DOMException("Aborted", "AbortError");
                throw new MedicalApiError(0, timedOut ? "REQUEST_TIMEOUT" : "NETWORK_ERROR");
            } finally {
                clearTimeout(timer); options.signal?.removeEventListener("abort", abort);
            }
        }
        return Object.freeze({ resolve, fetch: fetchApi });
    }
    function createClient({ cookieFetch = (...args) => {
        if (!globalThis.window?.StaffAuth) throw new MedicalApiError(0, "STAFF_AUTH_REQUIRED");
        return globalThis.window.StaffAuth.cookieFetch(...args);
    } } = {}) {
        // No login/logout/session state here. Production requests go through the existing Session owner.
        async function get(path, signal) {
            try { return await readJson(await cookieFetch(path, { method: "GET", signal })); }
            catch (error) {
                if (error instanceof MedicalApiError || error?.name === "AbortError") throw error;
                throw new MedicalApiError(0, "NETWORK_ERROR");
            }
        }
        const id = value => { if (!uuid(value)) throw new MedicalApiError(400, "INVALID_INPUT"); return value; };
        function unique(items, key) {
            if (new Set(items.map(item => item[key])).size !== items.length) invalid();
            return items;
        }
        return Object.freeze({
            async cases(page = 1, pageSize = 20, signal) {
                if (!Number.isSafeInteger(page) || page < 1 || page > casePageLimit ||
                    !Number.isSafeInteger(pageSize) || pageSize < 1 || pageSize > 100)
                    throw new MedicalApiError(400, "INVALID_PAGE");
                const values = await get(`/api/cases?page=${page}&pageSize=${pageSize}`, signal);
                if (!Array.isArray(values) || values.length > pageSize) invalid();
                return unique(values.map(caseDto), "caseId");
            },
            async searchCases({filter='all',search='',sort='default',page=1,pageSize=20}={},signal) {
                if(!['default','newest','oldest','code'].includes(sort)||!['all','pending-contact','in-progress','completed'].includes(filter)||typeof search!=='string'||
                    !Number.isSafeInteger(page)||page<1||page>casePageLimit||!Number.isSafeInteger(pageSize)||pageSize<1||pageSize>100)
                    throw new MedicalApiError(400,'INVALID_INPUT');
                const query=new URLSearchParams({filter,sort,page:String(page),pageSize:String(pageSize)});if(search)query.set('search',search);
                const value=await get('/api/cases/search?'+query,signal);
                if(!value||value.page!==page||value.pageSize!==pageSize||!Number.isInteger(value.totalCount)||value.totalCount<0||value.totalCount>2147483647||
                    !Array.isArray(value.items)||value.items.length!==Math.min(pageSize,Math.max(0,value.totalCount-(page-1)*pageSize)))invalid();
                return {items:unique(value.items.map(caseDto),'caseId'),totalCount:value.totalCount,page: value.page,pageSize:value.pageSize};
            },
            async caseDetail(caseId, signal) {
                const value = await get(`/api/cases/${id(caseId)}`, signal);
                const result = caseDto(value);
                if (result.caseId !== caseId) invalid();
                // Detail-only allowlist. Lists keep their original child-only projection.
                if (Object.hasOwn(value, "primaryContact")) {
                    const contact = value.primaryContact;
                    result.primaryContact = contact === null ? null :
                        contact && typeof contact === "object" && !Array.isArray(contact) ?
                            Object.fromEntries(["guardianId", "displayName", "phone", "email", "relationship", "isPrimaryContact", "linkStatus", "revision"]
                                .filter(key => Object.hasOwn(contact, key)).map(key => [key, contact[key]])) : {};
                }
                return result;
            },
            async tasks(caseId, signal) {
                const values = await get(`/api/cases/${id(caseId)}/tasks`, signal);
                if (!Array.isArray(values)) invalid();
                return unique(values.map(value => taskDto(value, caseId)), "taskId");
            },
            async questionnaireVersions(caseId, signal) {
                const forms = await get("/api/cases/" + id(caseId) + "/questionnaire-versions", signal);
                if (!Array.isArray(forms)) invalid();
                const versions = [];
                for (const form of forms) {
                    if (!form || !text(form.title) || !Array.isArray(form.versions)) invalid();
                    for (const version of form.versions) {
                        if (!version || !uuid(version.questionnaireVersionId) || !text(version.versionNumber) ||
                            !["PARENT", "TEACHER"].includes(version.respondentRole) || version.versionStatus !== "PUBLISHED") invalid();
                        const recommendations=Array.isArray(form.recommendedVersions)?form.recommendedVersions.filter(r=>r?.respondentRole===version.respondentRole):[];
                        const recommendedId=recommendations.length===1&&uuid(recommendations[0].questionnaireVersionId)?recommendations[0].questionnaireVersionId:null;
                        versions.push({ ...version, questionnaireId: form.questionnaireId, questionnaireTitle: form.title, recommendedQuestionnaireVersionId:recommendedId });
                    }
                }
                return unique(versions, "questionnaireVersionId");
            },
            async assignTask(caseId, { questionnaireVersionId, respondentRole, assignmentRound, isRequired }) {
                const path = "/api/cases/" + id(caseId) + "/tasks";
                id(questionnaireVersionId);
                if (!["PARENT", "TEACHER"].includes(respondentRole) || !Number.isInteger(assignmentRound) ||
                    assignmentRound < 1 || assignmentRound > 2147483647 || typeof isRequired !== "boolean")
                    throw new MedicalApiError(400, "INVALID_INPUT");
                const response = await cookieFetch(path, { method: "POST", headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({ questionnaireVersionId, respondentRole, assignmentRound, isRequired }) });
                const task = await readJson(response);
                const location = response.headers.get("Location");
                const origin = globalThis.location?.origin || "https://same-origin.invalid";
                let target;
                try { if (location) target = new URL(location, origin); } catch { invalid(); }
                if (response.status !== 201 || !target || target.origin !== origin || target.pathname !== path ||
                    target.search || target.hash || target.username || target.password ||
                    !uuid(task?.taskId) || task.caseId !== caseId ||
                    task.questionnaireVersionId !== questionnaireVersionId || task.respondentRole !== respondentRole ||
                    task.assignmentRound !== assignmentRound || task.isRequired !== isRequired || task.taskStatus !== "PENDING") invalid();
                return task;
            },
            async assignBatch(caseId, items) {
                id(caseId);
                if (!Array.isArray(items) || items.length < 1 || items.length > 50 ||
                    items.some(x => !uuid(x?.questionnaireVersionId) || !['PARENT','TEACHER'].includes(x.respondentRole) ||
                        !Number.isInteger(x.assignmentRound) || x.assignmentRound < 1 || x.assignmentRound > 2147483647 || x.isRequired !== true) ||
                    new Set(items.map(x=>x.assignmentRound)).size !== 1 || new Set(items.map(x=>x.questionnaireVersionId)).size !== items.length)
                    throw new MedicalApiError(400, 'INVALID_INPUT');
                const body = {items:items.map(({questionnaireVersionId,respondentRole,assignmentRound})=>({questionnaireVersionId,respondentRole,assignmentRound,isRequired:true}))};
                const response = await cookieFetch(`/api/cases/${caseId}/tasks/batch`, {method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
                const value = await readJson(response);
                if (![200,201].includes(response.status) || typeof value?.replayed !== 'boolean' || value.replayed !== (response.status===200) ||
                    !Array.isArray(value.items) || value.items.length !== items.length || new Set(value.items.map(x=>x.taskId)).size !== items.length || new Set(value.items.map(x=>x.questionnaireVersionId+':'+x.respondentRole)).size !== items.length ||
                    value.items.some(x=>!uuid(x.taskId)||!items.some(i=>i.questionnaireVersionId===x.questionnaireVersionId&&i.respondentRole===x.respondentRole&&i.assignmentRound===x.assignmentRound)||!['PENDING','IN_PROGRESS','SUBMITTED','CANCELLED'].includes(x.taskStatus))) invalid();
                return value;
            },
            async taskCompletion(caseId, signal) {
                return completionDto(await get(`/api/cases/${id(caseId)}/tasks/completion`, signal), caseId);
            }
        });
    }
    return { createTransport, createClient, readJson, staffPagePath, MedicalApiError, uuid, casePageLimit, caseDto, taskDto, completionDto, currentRoundDto };
});
