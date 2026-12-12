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
        if (input?.clearAddress === true && value.address === null) value.clearAddress=true;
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
    const masked = x => typeof x === 'string' && (/[○〇●*＊•]/.test(x) || ['未提供','已遮罩'].includes(x));
    function createClient({ cookieFetch, allowCandidateRequests = false, canReadSensitive = () => true, onConfirmedSave = () => {} } = {}) {
        async function json(id,suffix='',body) {
            if(!allowCandidateRequests||typeof cookieFetch!=='function'||!api.uuid(id))throw new EditError(403);
            let r;try{r=await cookieFetch(`/api/cases/${id}${suffix}`,{method:body?'PUT':'GET',cache:'no-store',redirect:'error',headers:{Accept:'application/json',...(body?{'Content-Type':'application/json'}:{})},...(body?{body:JSON.stringify(body)}:{})});}catch{throw new EditError(0,!!body);}
            if(r.status!==200)throw new EditError(r.status,!!body&&(r.status>=500||r.status<400));
            try{if(!r.headers.get('content-type')?.includes('application/json'))throw Error();return await r.json();}catch{throw new EditError(0,!!body);}
        }
        async function load(id){
            const ordinary=await json(id);api.caseDto(ordinary);if(ordinary.caseId!==id)throw new EditError(0);
            let raw=ordinary,sensitiveAvailable=false;
            try{if(!canReadSensitive())throw new EditError(403);const sensitive=await json(id,'/sensitive');api.caseDto(sensitive);
                if(sensitive.caseId!==id||masked(sensitive.childName)||masked(sensitive.address))throw new EditError(0);
                raw=sensitive;sensitiveAvailable=true;
            }catch(error){if(error.status===401)throw error;}
            let binding=null;try{binding=await json(id,'/parent-binding-status');}catch{}
            return {...raw,nationalId:raw.nationalId==null?null:api.caseDto(raw).nationalId,sensitiveAvailable,
                primaryContact:model.primaryContactView(raw),contact:raw.primaryContact??null,
                identityEditable:sensitiveAvailable&&binding?.caseId===id&&binding?.bindingStatus==='UNBOUND'};
        }
        async function refresh(id){try{return await load(id);}catch{const e=new EditError(0,true);e.confirmed=true;e.message='已儲存，但重新查詢失敗；請重新載入確認。';throw e;}}
        return Object.freeze({load,async save(id,input){
            const body=Object.fromEntries(fields.filter(k=>Object.hasOwn(input,k)&&input[k]!==undefined).map(k=>[k,input[k]]));
            if(masked(body.childName)||masked(body.address))throw new EditError(400);
            if(body.address===null&&input.clearAddress===true)body.clearAddress=true;
            const value=await json(id,'',body);api.caseDto(value);if(value.caseId!==id||value.revision!==body.revision+1)throw new EditError(0,true);
            try{onConfirmedSave(id);}catch{}return refresh(id);
        },async savePrimaryContact(id,input){
            const body=Object.fromEntries(['caseRevision','guardianRevision','relationship','displayName','phone','email'].filter(k=>Object.hasOwn(input,k)).map(k=>[k,input[k]]));
            if(!Number.isInteger(body.caseRevision)||body.caseRevision<0||!Number.isInteger(body.guardianRevision)||body.guardianRevision<0||
                !['FATHER','MOTHER','GRANDPARENT','RELATIVE','GUARDIAN','CAREGIVER','OTHER'].includes(body.relationship)||['displayName','phone','email'].some(k=>masked(body[k])))throw new EditError(400);
            const value=await json(id,'/primary-contact',body);api.caseDto(value);if(value.caseId!==id)throw new EditError(0,true);return refresh(id);
        }});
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
