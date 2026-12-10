(() => {
    "use strict";
    if (typeof document === "undefined") return;
    const $ = id => document.getElementById(id);
    const state = $("response-state"), record = $("response-record");
    if (!state || !record) return;
    let download=null;
    function showState(message) {
        download?.dispose();download=null;
        record.hidden = true; state.hidden = false; state.textContent = message;
        $("response-demo-label").hidden = true;
        $("response-respondent-row").hidden = true;
        // A deleted or no-longer-submitted fixture must not leave old answers in the page.
        ["response-name", "response-version", "response-case-code", "response-case-name", "response-role",
            "response-submitted", "response-status", "response-score-status", "response-score-note",
            "response-question-count", "response-observation", "response-score-cards", "response-score-meta",
            "response-questions", "response-respondent"].forEach(id => $(id).replaceChildren());
        document.title = "問卷填答詳細｜早療智慧動態照護系統";
    }
    let revision = 0;
    async function render() {
        const current = ++revision;
        try {
            const params = new URLSearchParams(location.search);
            const caseIds = params.getAll("caseId");
            const caseId = caseIds.length === 1 && window.MedicalApi?.uuid(caseIds[0]) ? caseIds[0] : null;
            const href = caseId ? "case-detail.html?source=api&caseId=" + encodeURIComponent(caseId) + "#shared-tasks" : "cases.html?source=api";
            $("response-back-top").href = href;
            $("response-back-bottom").href = href;
            if (!window.MedicalParentResult) return showState("尚未提供正式結果");
            const ids = params.getAll("taskId"), user = window.StaffAuth?.getCurrentUser();
            showState("正在載入填答結果…");
            if (!caseId || ids.length !== 1 || !window.MedicalApi.uuid(ids[0])) return showState("請從個案表單紀錄選擇已提交的問卷。");
            if (!user) return showState("請先完成醫療端登入，再查閱填答結果。");
            if(!window.StaffAuth.hasPermission('questionnaire.result.read'))return showState('您沒有查閱此填答結果的權限。');
            try {
                const client=window.MedicalApi.createClient();
                const [tasks,detail]=await Promise.all([client.tasks(caseId),client.caseDetail(caseId)]);
                if(current!==revision)return;
                const task=tasks.find(t=>t.taskId===ids[0]);
                if(!task||task.taskStatus!=='SUBMITTED')return showState('此任務尚未提交或無可查閱的結果。');
                const result = await window.MedicalParentResult.createClient({ cookieFetch: (...args) => window.StaffAuth.cookieFetch(...args) }).readWithDefinition(caseId, ids[0],task.respondentRole,task.questionnaireVersionId);
                result.caseCode=detail.caseCode;
                result.caseName=detail.childName;
                result.versionNumber=task.versionNumber;
                if (current !== revision || window.StaffAuth?.getCurrentUser()?.userId !== user.userId) return;
                window.MedicalParentResult.present(document, result);
                download=window.MedicalExcelDownload.attach(document,{enabled:true,
                    client:window.MedicalExcelDownload.createClient({enabled:true,cookieFetch:(...args)=>window.StaffAuth.cookieFetch(...args)}),
                    getContext:()=>({caseId,taskId:task.taskId,taskStatus:task.taskStatus,sessionKey:user.userId+':'+current,
                        exportAllowed:current===revision&&window.StaffAuth.getCurrentUser()===user&&window.StaffAuth.hasPermission('form.export')})});
                $("response-export-note").textContent=window.StaffAuth.hasPermission('form.export')
                    ? '下載原始填答紀錄，可於 Excel 開啟及離線整理。' : '您沒有匯出此份表單的權限。';
                state.hidden = true; record.hidden = false;
            } catch (error) {
                if (current === revision) showState(({401:"登入已逾時，請重新登入。",403:"您沒有查閱此填答結果的權限。",404:"此任務目前無可查閱的結果；請確認已提交且具有個案權限。",409:"結果與歷史問卷版本不一致，請重新查詢。",503:"結果服務暫時無法使用。"})[error.status] || "無法取得有效的原始填答結果。");
            }
        } catch { if (current === revision) showState("暫時無法讀取填答紀錄，請返回表單紀錄重新選擇。"); }
    }
    render();
    void window.StaffAuth?.requireStaffSession();
    window.addEventListener("pageshow", render);
    window.addEventListener("storage", render);
    document.addEventListener("staff-authenticated", render);
    document.addEventListener("staff-permissions-changed", () => {
        revision++; showState("請重新確認登入權限後查閱結果。");
    });
    window.addEventListener("pagehide", () => { revision++; showState("請重新載入填答結果。"); });
})();
