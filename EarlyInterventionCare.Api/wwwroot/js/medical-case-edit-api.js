(function (root, factory) {
    const common = typeof module === "object" && module.exports;
    const value = factory(common ? require("./medical-api.js") : root.MedicalApi, common ? require("./medical-case-model.js") : root.MedicalCases);
    if (common) module.exports = value; else root.MedicalCaseEditCandidate = value;
})(typeof window === "object" ? window : globalThis, function (api, model) {
    "use strict";
    // PUT sends editable case fields only. Address may be null.
    const fields = ["childName", "birthDate", "sex", "address", "revision"];
    const date = x => typeof x === "string" && /^\d{4}-\d{2}-\d{2}$/.test(x) && !x.startsWith("0000") &&
        Number.isFinite(Date.parse(x + "T00:00:00Z")) && new Date(x + "T00:00:00Z").toISOString().slice(0, 10) === x;
    function validate(input, today) {
        const errors = {};
        const value = { childName: typeof input?.childName === "string" ? input.childName.trim() : "",
            birthDate: input?.birthDate, sex: input?.sex,
            address: typeof input?.address === "string" ? input.address.trim() || null : input?.address, revision: input?.revision };
        if (!value.childName || value.childName.length > 100) errors.childName = "姓名為必填，最多 100 字。";
        const oldest = date(today) ? String(Number(today.slice(0,4))-120).padStart(4,"0")+today.slice(4) : "";
        const minimum = date(oldest) ? oldest : oldest.slice(0,8)+"28";
        if (!date(today) || !date(value.birthDate) || value.birthDate > today || value.birthDate < minimum) errors.birthDate = "請輸入有效且非未來的出生日期（120 年內）。";
        if (!["MALE","FEMALE","UNKNOWN"].includes(value.sex)) errors.sex = "請選擇有效性別。";
        if (value.address !== undefined && value.address !== null && (typeof value.address !== "string" || value.address.length > 300)) errors.address = "地址最多 300 字，無資料時可留空。";
        if (value.address === undefined) delete value.address;
        if (!Number.isInteger(value.revision) || value.revision < 0 || value.revision >= 4294967295) errors.revision = "個案版本無效，請重新載入。";
        return { ok: Object.keys(errors).length === 0, value, errors };
    }
    class EditError extends Error {
        constructor(status, uncertain = false) {
            super(({401:"登入已逾時，請重新登入。",403:"您沒有編輯此個案的權限。",404:"找不到可編輯的個案。",
                409:"資料已更新，請保留輸入並重新載入確認後再儲存。",400:"請確認欄位內容。"})[status] ||
                (uncertain ? "無法確認儲存結果，請先重新查核，勿重複送出。" : "暫時無法載入個案，請稍後重試。"));
            this.status = status; this.uncertain = uncertain;
        }
    }
    function createClient({ cookieFetch, allowCandidateRequests = false, onConfirmedSave = () => {} } = {}) {
        async function request(id, body) {
            if (!allowCandidateRequests || typeof cookieFetch !== "function" || !api.uuid(id)) throw new EditError(403);
            let response;
            try { response = await cookieFetch(`/api/cases/${id}`, { method: body ? "PUT" : "GET", cache: "no-store", redirect: "error",
                headers: { Accept: "application/json", ...(body ? {"Content-Type":"application/json"} : {}) }, ...(body ? { body: JSON.stringify(body) } : {}) }); }
            catch { throw new EditError(0, Boolean(body)); }
            if (response.status !== 200) throw new EditError(response.status, Boolean(body) && (response.status >= 500 || response.status < 400));
            try {
                if (!response.headers.get("content-type")?.includes("application/json")) throw Error();
                const raw = await response.json();
                api.caseDto(raw); // Validate common wire shape; its masked display result is not editable data.
                if (typeof raw.childName !== "string" || !raw.childName.trim() || raw.childName.length > 100 ||
                    /[○●*]/.test(raw.childName) ||
                    raw.address !== null && (raw.address.length > 300 || /[○●*]/.test(raw.address) || ["未提供","已遮罩"].includes(raw.address))) throw Error();
                const dto = Object.fromEntries(["caseId","caseCode","childName","birthDate","sex","address","caseStatus","revision","createdAtUtc","updatedAtUtc"].map(k=>[k,raw[k]]));
                dto.primaryContact = model.primaryContactView(raw); // Same masked projection as the basic tab; never retain raw contact fields.
                dto.nationalId = raw.nationalId === null ? null : api.caseDto(raw).nationalId;
                if (dto.caseId !== id || body && (dto.revision !== body.revision + 1 || fields.slice(0,-1).some(k => Object.hasOwn(body,k) && dto[k] !== body[k]))) throw Error();
                if (body) {
                    try { onConfirmedSave(id); } catch {}
                    try { return await request(id); }
                    catch { const error=new EditError(0,true);error.confirmed=true;error.message='已儲存，但重新查詢失敗；請重新載入確認。';throw error; }
                }
                return dto;
            } catch (error) { if(error?.confirmed)throw error;throw new EditError(0, Boolean(body)); }
        }
        return Object.freeze({ load: id => request(id), save: (id, body) => request(id, Object.fromEntries(fields.filter(k=>Object.hasOwn(body,k)&&body[k]!==undefined).map(k=>[k,body[k]]))) });
    }
    function createFlow({ client, getContext, today }) {
        let state = {phase:"idle"}, version = 0, scope = "", writing = false;
        const key = () => {const c=getContext();return c && api.uuid(c.caseId) && c.role === "CASE_MANAGER" && typeof c.sessionKey === "string" && c.sessionKey ? JSON.stringify([c.caseId,c.sessionKey]) : "";};
        function clear() { version++;scope="";state={phase:"idle"}; }
        function snapshot() { if(scope && key()!==scope) clear();return {...state, dto:state.dto ? {...state.dto}:null}; }
        async function load() {
            if(writing) return snapshot();
            const k=key(), context=getContext();clear();if(!k){state={phase:"error",status:403,message:new EditError(403).message};return snapshot();}
            scope=k;const v=++version;state={phase:"loading"};
            try {const dto=await client.load(context.caseId);if(v===version&&key()===k) state={phase:"ready",dto};}
            catch(e){if(v===version&&key()===k)state={phase:"error",status:e.status||0,message:e instanceof EditError?e.message:new EditError(0).message};}
            return snapshot();
        }
        async function save(input) {
            snapshot();if(writing||state.phase!=="ready"||!key())return snapshot();
            const check=validate({...input,revision:state.dto.revision},today());
            if(!check.ok){state={...state,errors:check.errors};return snapshot();}
            const k=key(),v=version,id=getContext().caseId;writing=true;state={...state,phase:"saving",errors:null};
            try {const dto=await client.save(id,check.value);if(v===version&&key()===k)state={phase:"saved",dto,message:"變更已由服務確認；請重新查閱個案。"};}
            catch(e){if(v===version&&key()===k){state={...state,phase:e?.status===400?"ready":e?.status===409?"conflict":"error",status:e?.status||0,uncertain:e?.uncertain!==false&&e?.status!==400&&e?.status!==409,message:e instanceof EditError?e.message:new EditError(0,true).message};if([401,403,404].includes(e?.status))state={...state,dto:null};}}
            finally{writing=false;}
            return snapshot();
        }
        function clearError(field){if(state.errors){const errors={...state.errors};delete errors[field];state={...state,errors:Object.keys(errors).length?errors:null};}}
        function statusChanged() {
            if(state.dto) state={...state,phase:"conflict",message:state.phase==="saved"?"個案狀態已更新；先前基本資料已儲存。請重新載入個案後再編輯。":"個案狀態已更新。若有尚未儲存的基本資料，請先保留輸入；重新載入個案後再儲存。"};
        }
        return Object.freeze({load,save,snapshot,clear,clearError,statusChanged});
    }
    return Object.freeze({validate,createClient,createFlow,EditError});
});
