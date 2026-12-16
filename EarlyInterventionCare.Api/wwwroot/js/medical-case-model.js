(function (root, factory) {
    const api = typeof module === "object" && module.exports ? require("./medical-api.js") : root.MedicalApi;
    const model = factory(api);
    if (typeof module === "object" && module.exports) module.exports = model;
    else root.MedicalCases = model;
})(typeof window === "undefined" ? globalThis : window, function (api) {
    "use strict";
    const labels = { NEW: "新建", TO_CONTACT: "待聯繫", APPOINTED: "已預約", WAITING_FORM: "待填表",
        FORM_COMPLETED: "表單已完成", COMPLETED: "已結案" };
    const filterLabels=Object.freeze({all:'全部','pending-contact':'待聯繫','in-progress':'進行中',completed:'已完成'});
    const category=status=>['NEW','TO_CONTACT'].includes(status)?'pending-contact':['APPOINTED','WAITING_FORM','FORM_COMPLETED'].includes(status)?'in-progress':status==='COMPLETED'?'completed':['pending-contact','in-progress','completed'].includes(status)?status:null;
    const missing = "未提供";
    const relationshipLabels = Object.freeze({ FATHER: "父親", MOTHER: "母親", GRANDPARENT: "祖父母", RELATIVE: "其他親屬", GUARDIAN: "監護人", CAREGIVER: "照顧者", OTHER: "其他" });
    const own = (object, key) => Object.hasOwn(object, key);
    const nonblank = value => typeof value === "string" && value.trim().length > 0;
    const validEmail = value => /^[a-zA-Z0-9.!#$%&'*+\/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?)*$/.test(value);
    function primaryContactView(dto) {
        const contact = dto.primaryContact;
        // No legacy Demo lookup. Missing or malformed contact never destroys valid child data.
        const absent = { contactName: missing, relationship: missing, phone: missing, email: missing };
        if (contact == null) return Object.freeze({ ...absent, primaryContactState: own(dto, "primaryContact") ? "none" : "omitted" });
        if (!api.uuid(contact?.guardianId) || contact?.isPrimaryContact !== true || contact?.linkStatus !== "ACTIVE" ||
            !Number.isInteger(contact?.revision) || contact.revision < 0 || contact.revision > 4294967295 ||
            typeof contact !== "object" || Array.isArray(contact) || !nonblank(contact.displayName) ||
            !own(relationshipLabels, contact.relationship) || typeof contact.phone !== "string" ||
            !(contact.phone === "******" || /^[0-9]{4}\*{6}$/.test(contact.phone) || /^09[\d*＊○●]{8}$/.test(contact.phone)) ||
            contact.email != null && (typeof contact.email !== "string" ||
                contact.email !== "" && !validEmail(contact.email)))
            return Object.freeze({ ...absent, primaryContactState: "invalid" });
        const chars = Array.from(contact.displayName.trim());
        const email = contact.email;
        return Object.freeze({
            contactName: chars.length < 2 ? "○" : chars[0] + "○".repeat(Math.max(1, chars.length - 2)) + (chars.length > 2 ? chars.at(-1) : ""),
            relationship: relationshipLabels[contact.relationship],
            phone: contact.phone === "******" ? contact.phone : contact.phone.slice(0, 4) + "***" + contact.phone.slice(-3),
            email: email ? email[0] + "***@" + email.split("@")[1] : missing,
            guardianId: contact.guardianId, isPrimaryContact: contact.isPrimaryContact, linkStatus: contact.linkStatus,
            contactRevision: contact.revision, primaryContactState: "provided" });
    }
    function route(search = "", config = {}) {
        const params = new URLSearchParams(search);
        const sources = params.getAll("source"), ids = params.getAll("caseId");
        // An explicit ID must never select a static Demo child's page, including legacy/wrong ID parameters.
        const requested = config.caseSource || "demo";
        const invalid = sources.length > 1 || ids.length > 1 || params.has("id") ||
            sources.some(s => s !== "api") || !["api", "demo"].includes(requested);
        return Object.freeze({ mode: requested === "api" || sources.length || ids.length || invalid ? "api" : "demo",
            caseId: ids.length === 1 ? ids[0] : null, invalid });
    }
    function toViewModel(dto) {
        const value = api.caseDto(dto);
        return Object.freeze({ id: value.caseId, name: value.childName, status: value.caseStatus,
            statusLabel: labels[value.caseStatus], statusClass: value.caseStatus === "COMPLETED" ? "completed" :
                ["NEW", "TO_CONTACT"].includes(value.caseStatus) ? "pending-contact" : "in-progress",
            code: value.caseCode, updatedAt: new Date(value.updatedAtUtc).toISOString(), priority: null,
            sex: { MALE: "男", FEMALE: "女", UNKNOWN: "未知" }[value.sex], birthDate: value.birthDate.replaceAll("-", "/"),
            nationalId: value.nationalId, address: value.address, revision: value.revision, createdAtUtc: value.createdAtUtc,
            ...primaryContactView(dto),
            detailHref: "case-detail.html?source=api&caseId=" + encodeURIComponent(value.caseId) });
    }
    function createApiAdapter(client) {
        return Object.freeze({ mode: "api", list: (page, pageSize) => client.cases(page, pageSize),
            detail: id => client.caseDetail(id) });
    }
    function createDemoAdapter(records) {
        return Object.freeze({ mode: "demo", async list() { return records.map(record => ({ ...record })); } });
    }
    function errorView(error) {
        const status = Number(error?.status) || 0;
        const messages = { 401: "登入狀態已失效，請重新登入。", 403: "您沒有存取此個案資料的權限。",
            404: "找不到指定個案，或此個案目前不可見。", 503: "個案服務暫時無法使用，請稍後再試。" };
        return Object.freeze({ status, message: messages[status] || (error?.code === "INVALID_RESPONSE" ?
            "個案服務回應格式異常，請稍後再試。" : "無法讀取個案資料，請稍後再試。") });
    }
    function selectRows(rows, { search = "", status = "all", sort = "default", mode = "demo" } = {}) {
        const query = search.trim().toLocaleLowerCase();
        return rows.filter(row => row.name.toLocaleLowerCase().includes(query) || (row.code || row.id).toLocaleLowerCase().includes(query))
            .filter(row => status === "all" || (Object.hasOwn(filterLabels,status)?category(row.status)===status:row.status===status))
            .sort((a, b) => {
                if (sort === "code") return (a.code || a.id).localeCompare(b.code || b.id);
                if (mode === "demo" && sort === "default" && status !== "completed") {
                    const priority = Number(b.priority === "high") - Number(a.priority === "high");
                    if (priority) return priority;
                }
                return sort === "oldest" ? a.updatedAt.localeCompare(b.updatedAt) : b.updatedAt.localeCompare(a.updatedAt);
            });
    }
    function createSearchStore(client,{onChange=()=>{},canRead=()=>true}={}) {
        let epoch=0,pendingKey=null,state={phase:'loading',rows:[],totalCount:0,page:1,pageSize:20,filter:'all',search:'',error:null};
        const snapshot=()=>({...state,rows:state.rows.map(row=>({...row}))});
        const publish=patch=>{state={...state,...patch};onChange(snapshot());};
        const clearData=()=>{epoch++;pendingKey=null;publish({phase:'loading',rows:[],totalCount:0,error:null});};
        function fail(error){epoch++;pendingKey=null;publish({phase:'error',rows:[],totalCount:0,error:errorView(error)});}
        async function search(query={}) {
            const q={filter:'all',search:'',page:1,pageSize:20,...query},key=JSON.stringify(q);
            if(pendingKey===key&&state.phase==='loading')return snapshot();
            const request=++epoch;pendingKey=key;publish({...q,phase:'loading',rows:[],totalCount:0,error:null});
            try{
                if(!canRead())throw new api.MedicalApiError(403,'FORBIDDEN');
                let result=await client.searchCases(q);
                if(request!==epoch)return snapshot();
                // A shrinking result can invalidate the selected page. Requery once, without changing the conditions.
                const last=Math.max(1,Math.ceil(result.totalCount/result.pageSize));
                if(result.page>last){
                    if(!canRead())throw new api.MedicalApiError(403,'FORBIDDEN');
                    result=await client.searchCases({...q,page:last});if(request!==epoch)return snapshot();
                }
                if(!canRead())throw new api.MedicalApiError(403,'FORBIDDEN');
                const rows=result.items.map(toViewModel);
                publish({phase:rows.length?'ready':'empty',rows,totalCount:result.totalCount,page:result.page,pageSize:result.pageSize});
            }catch(error){if(request===epoch)publish({phase:'error',rows:[],totalCount:0,error:errorView(error)});}
            finally{if(request===epoch)pendingKey=null;}
            return snapshot();
        }
        return {snapshot,search,clearData,invalidate:clearData,fail};
    }
    function createStore(adapter, { onChange = () => {}, canRead = () => true } = {}) {
        let revision = 0;
        const defaultPageSize = adapter.mode === "api" ? 20 : 10;
        let state = { phase: "loading", rows: [], detail: null, error: null, page: 1, pageSize: defaultPageSize, hasNext: false, mode: adapter.mode };
        const snapshot = () => ({ ...state, rows: state.rows.map(row => ({ ...row })), detail: state.detail ? { ...state.detail } : null });
        function publish(patch) { state = { ...state, ...patch }; onChange(snapshot()); }
        function clearData() { publish({ phase: "loading", rows: [], detail: null, hasNext: false, error: null }); }
        function invalidate() { revision++; publish({ phase: "loading", rows: [], detail: null, hasNext: false, error: null }); }
        function fail(error) { revision++; publish({ phase: "error", rows: [], detail: null, hasNext: false, error: errorView(error) }); }
        async function load(kind, value, pageSize = defaultPageSize) {
            const current = ++revision;
            publish({ phase: "loading", rows: [], detail: null, hasNext: false, error: null,
                ...(kind === "list" ? { page: value, pageSize } : {}) });
            try {
                if (!canRead()) throw new api.MedicalApiError(401, "SESSION_REQUIRED");
                if (kind === "detail" && !api.uuid(value)) throw new api.MedicalApiError(404, "CASE_NOT_FOUND");
                const result = kind === "list" ? await adapter.list(value, pageSize) : await adapter.detail(value);
                if (current !== revision) return;
                if (!canRead()) throw new api.MedicalApiError(401, "SESSION_REQUIRED");
                if (kind === "detail") {
                    const detail = toViewModel(result);
                    if (detail.id !== value) throw new api.MedicalApiError(0, "INVALID_RESPONSE");
                    publish({ phase: "ready", detail });
                } else {
                    if (!Array.isArray(result) || (adapter.mode === "api" && result.length > pageSize)) throw new api.MedicalApiError(0, "INVALID_RESPONSE");
                    const rows = adapter.mode === "api" ? result.map(toViewModel) : result;
                    if (new Set(rows.map(row => row.id)).size !== rows.length) throw new api.MedicalApiError(0, "INVALID_RESPONSE");
                    publish({ phase: rows.length ? "ready" : "empty", rows,
                        hasNext: adapter.mode === "api" && rows.length === pageSize && value < api.casePageLimit });
                }
            } catch (error) {
                if (current === revision) publish({ phase: "error", rows: [], detail: null, hasNext: false, error: errorView(error) });
            }
        }
        return { snapshot, clearData, invalidate, fail, list: (page = 1, pageSize = defaultPageSize) => load("list", page, pageSize), detail: id => load("detail", id) };
    }
    return { route, labels, filterLabels, category, createSearchStore, missing, primaryContactView, toViewModel, createApiAdapter, createDemoAdapter, selectRows, createStore };
});
