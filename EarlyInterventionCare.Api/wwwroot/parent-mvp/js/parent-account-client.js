"use strict";
// Shared account client; independent of the page DOM for request and race-condition tests.
(function (root) {
 function createClient(session, fetcher) {
  return async function api(path, options = {}) {
   const id = "[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}";
   const method = options.method || "GET";
   const accepted = method === "GET" && (["/api/parent/profile","/api/parent/consent/context"].includes(path) ||
    new RegExp("^/api/parent/(?:cases\\?page=[1-9]\\d{0,5}&pageSize=100|cases/"+id+"/(?:tasks|teacher-invitation)|tasks/"+id+"/(?:questionnaire|draft|receipt))$","i").test(path)) ||
    method === "POST" && (new RegExp("^/api/parent/cases/"+id+"/teacher-(?:invitation|participation)$","i").test(path) || ["/api/parent/bindings","/api/parent/consent"].includes(path) ||
     new RegExp("^/api/parent/tasks/"+id+"/submit$","i").test(path)) ||
    method === "PUT" && new RegExp("^/api/parent/tasks/"+id+"/draft$","i").test(path);
   if (!accepted) throw Object.assign(new Error("此操作未開放。"),{status:400,code:"ROUTE_NOT_ALLOWED"});
   const token = session.token();
   if (!token) throw Object.assign(new Error("請先登入家長帳號。"), {status:401});
   let response;
   try { response = await fetcher(path, {...options, headers:{...(method === "POST" && path.endsWith("/submit") ? {"Idempotency-Key":options.headers?.["Idempotency-Key"]} : {}), Authorization:"Bearer " + token, "Content-Type":"application/json"}, cache:"no-store", credentials:"omit", redirect:"error"}); }
   catch {
    if (session.token() !== token) throw Object.assign(new Error("登入身分已變更，請重新載入。"), {status:401, code:"SESSION_CHANGED"});
    // A failed write may already have committed. Never retry automatically.
    throw Object.assign(new Error("連線中斷，無法確認操作結果。請檢查網路，重新載入資料確認後再操作。"), {status:0, code:"NETWORK_UNAVAILABLE"});
   }
   if (session.token() !== token) throw Object.assign(new Error("登入身分已變更，請重新載入。"), {status:401, code:"SESSION_CHANGED"});
   if (response.status === 401) {
    session.signOut();
    throw Object.assign(new Error("登入已逾期，請重新登入。"), {status:401});
   }
   if (response.status === 204) return null;
   let body;
   try { body = await response.json(); } catch {
    if (session.token() !== token) throw Object.assign(new Error("登入身分已變更，請重新載入。"), {status:401, code:"SESSION_CHANGED"});
    const message = response.status === 403 ? "目前沒有存取權限，請重新載入或聯絡醫護人員。" : response.status === 404 ? "找不到資料，或目前已無法存取。" : "無法確認操作結果，請重新載入資料後再操作。";
    throw Object.assign(new Error(message), {status:response.status, code:"INVALID_RESPONSE"});
   }
   if (session.token() !== token) throw Object.assign(new Error("登入身分已變更，請重新載入。"), {status:401, code:"SESSION_CHANGED"});
   if (!response.ok) throw Object.assign(new Error(response.status===429?"操作過於頻繁，請稍後再試。":response.status===403?"目前沒有存取權限。":response.status===404?"找不到資料，或目前已無法存取。":"暫時無法完成操作，請重新確認。"), {status:response.status, code:body?.code});
   return body;
  };
 }
 function summarize(tasks) {
  const active = tasks.filter(t => t.respondentRole === "PARENT" && t.taskStatus !== "CANCELLED");
  return { pending: active.filter(t => t.taskStatus === "PENDING").length, drafts: active.filter(t => t.taskStatus === "IN_PROGRESS").length,
   submitted: active.filter(t => t.taskStatus === "SUBMITTED").length,
   outstanding: active.filter(t => ["PENDING","IN_PROGRESS"].includes(t.taskStatus)).length };
 }
 function latestRequest() {
  let version = 0;
  return Object.freeze({ begin: () => ++version, current: value => value === version });
 }
 async function loadChildren(api) {
  const list=[];
  for(let page=1;page<=100000;page++){
   const rows=await api(`/api/parent/cases?page=${page}&pageSize=100`);
   if(!Array.isArray(rows)||rows.length>100)throw new Error("無法取得孩子資料，請重新載入。");
   list.push(...rows);if(rows.length<100)return list;
  }
  throw new Error("孩子資料過多，請聯絡承辦窗口。");
 }
 const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
 const validId = value => typeof value === "string" && guid.test(value) && value !== "00000000-0000-0000-0000-000000000000";
 const text = value => typeof value === "string" && value.trim().length > 0;
 async function loadTasks(api, caseId) {
  if (!validId(caseId)) throw new Error("孩子識別有誤，請重新載入孩子清單。");
  const tasks = await api(`/api/parent/cases/${caseId}/tasks`);
  if (!Array.isArray(tasks) || tasks.some(t => !t || !validId(t.taskId) || !validId(t.caseId) ||
      t.caseId.toLowerCase() !== caseId.toLowerCase() || !validId(t.questionnaireId) || !validId(t.questionnaireVersionId) ||
      !text(t.questionnaireTitle) || !text(t.versionNumber) || t.respondentRole !== "PARENT" ||
      !["PENDING", "IN_PROGRESS", "SUBMITTED"].includes(t.taskStatus) || typeof t.isRequired !== "boolean" ||
      !Number.isInteger(t.assignmentRound) || t.assignmentRound < 1) ||
      new Set(tasks.map(t => t.taskId.toLowerCase())).size !== tasks.length)
   throw new Error("問卷清單格式有誤，請重新載入或聯絡醫療團隊。");
  return tasks;
 }
 async function loadDefinition(api, taskId) {
  if (!validId(taskId)) throw new Error("問卷任務識別有誤，請重新載入任務清單。");
  const definition = await api(`/api/parent/tasks/${taskId}/questionnaire`);
  if (!definition || typeof definition.taskId !== "string" || definition.taskId.toLowerCase() !== taskId.toLowerCase() ||
      !validId(definition.questionnaireId) || !validId(definition.questionnaireVersionId) || !text(definition.title) || !text(definition.versionNumber) ||
      (definition.instructions != null && typeof definition.instructions !== "string") ||
      !Array.isArray(definition.questions) || !definition.questions.length || definition.questions.some(q =>
       !q || !text(q.questionId) || !text(q.text) || (definition.schemaVersion === "forms-v2" ? !(root.EarlyCareFormFields || (typeof require === "function" ? require("./form-fields.js") : null))?.valid(q) : q.type !== "singleChoice") ||
       !Number.isInteger(q.order) || q.order < 1 || typeof q.requiredOnSubmit !== "boolean" ||
       ((definition.schemaVersion !== "forms-v2" || q.options !== undefined) &&
        (!Array.isArray(q.options) || (definition.schemaVersion !== "forms-v2" && !q.options.length) || q.options.some(o => !o || typeof o.value !== "string" || !text(o.label)) || new Set(q.options.map(o => o.value)).size !== q.options.length))) ||
      new Set(definition.questions.map(q => q.questionId)).size !== definition.questions.length)
   throw new Error("問卷內容格式有誤，請重新載入或聯絡醫療團隊。");
  return definition;
 }
 async function bootstrap(api, ensureConsent) {
  let cases;
  try { cases = await loadChildren(api); }
  catch (error) {
   if (error.status !== 403 || !["CONSENT_REQUIRED","CONSENT_SCOPE_REQUIRED"].includes(error.code)) throw error;
  }
  if (cases?.length === 0) return { children: [], profiles: [] };
  await ensureConsent(api);
  return { children: await loadChildren(api), profiles: await api("/api/parent/profile") };
 }
 const api = Object.freeze({bootstrap,createClient, summarize, latestRequest,loadChildren,loadTasks,loadDefinition});
 if (typeof module !== "undefined" && module.exports) module.exports = api;
 else root.EarlyCareParentClient = api;
})(typeof window === "undefined" ? globalThis : window);
