/* Served only by MedicalRolePreviewServer. No storage, API writes, tokens or production registration. */
(() => {
    "use strict";
    const access = window.MedicalDemoAccess;
    if (!access?.active) return;
    const data = JSON.parse(document.getElementById("medical-role-results").textContent);
    const copy = value => JSON.parse(JSON.stringify(value));
    const tasks = () => data.filter(task => access.can("questionnaire.progress", task.caseId)).map(copy);
    const denied = () => { throw new Error("DEMO_CAPABILITY_DENIED"); };
    window.SharedDemo = Object.freeze({ tasks, read: () => ({ tasks: tasks(), grant: null }),
        assign: denied, grant: denied, verify: denied, revoke: denied, save: denied, reset: denied });
    window.MedicalDemo = Object.freeze({
        records: async (_, caseId) => access.run("questionnaire.progress", caseId,
            () => tasks().filter(task => task.caseId === caseId).map(task => ({ task, source: "medical-demo" }))),
        resolve: async (_, search) => {
            const p = new URLSearchParams(search);
            if (p.getAll("taskId").length !== 1 || p.getAll("caseId").length !== 1 || p.getAll("source").length !== 1 || p.get("source") !== "medical-demo") return null;
            const task = data.find(t => t.id === p.get("taskId") && t.caseId === p.get("caseId"));
            return task && access.can("questionnaire.result", task.caseId) ? { task: copy(task), source: "medical-demo" } : null;
        },
        caseHref: caseId => access.detailHref(caseId) + "#shared-tasks",
        availability: async () => access.can("case.list"), invalidate: () => {}
    });
})();
