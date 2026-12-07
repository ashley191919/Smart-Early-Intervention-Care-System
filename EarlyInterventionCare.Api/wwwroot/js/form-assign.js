(() => {
    "use strict";

    // Frontend integration fixtures: role-specific tasks in browser storage.
    // Assignment is separate from parent-issued teacher grants; no API or MySQL write.
    // Only SNAP-IV and Clancy currently have integrated questionnaire definitions.
    const form = document.querySelector("#form-assign-form");
    if (!form) return;

    const route = window.MedicalCases?.route(location.search, window.MedicalApiConfig) || { mode: "api", invalid: true };
    if (route.mode === "api") {
        setupFormal(form, route);
        return;
    }
    document.querySelector(".assign-case-summary").hidden = false;
    form.hidden = false;

    const checkboxes = Array.from(form.querySelectorAll('input[name="assignmentItems"]'));
    const rows = Array.from(form.querySelectorAll(".assign-form-row"));
    const formsGroup = form.querySelector("#assign-forms-group");
    const formsError = form.querySelector("#assign-forms-error");
    const selectedCount = form.querySelector("#assign-selected-count");
    const parentCount = form.querySelector("#assign-parent-count");
    const teacherCount = form.querySelector("#assign-teacher-count");
    const deadline = form.querySelector("#assignmentDeadline");
    const deadlineError = form.querySelector("#assign-deadline-error");
    const feedback = form.querySelector("#assign-feedback");
    const invitationDemo = form.querySelector("#assign-invitation-demo");
    const confirmButton = form.querySelector("#assign-confirm");

    function getSelectedItems() {
        return checkboxes.filter((checkbox) => checkbox.checked).map((checkbox) => ({
            formId: checkbox.dataset.formId==='conners'?'clancy':checkbox.dataset.formId,
            respondentRole: checkbox.dataset.respondentRole
        }));
    }

    function updateSelection() {
        const items = getSelectedItems();
        rows.forEach((row) => {
            const selected = Array.from(row.querySelectorAll('input[type="checkbox"]')).some((checkbox) => checkbox.checked);
            row.classList.toggle("is-selected", selected);
        });
        selectedCount.textContent = `已選擇 ${items.length} 個填答項目`;
        parentCount.textContent = `家長：${items.filter((item) => item.respondentRole === "parent").length} 份`;
        teacherCount.textContent = `教師：${items.filter((item) => item.respondentRole === "teacher").length} 份`;
        return items;
    }

    function setFormsError(message) {
        formsError.textContent = message;
        formsError.hidden = message === "";
        formsGroup.setAttribute("aria-invalid", String(message !== ""));
    }

    function validateDeadline() {
        let message = "";
        if (deadline.value.trim() === "") message = "請設定填寫期限";
        else if (!deadline.validity.valid) message = "請設定有效的填寫期限";

        deadlineError.textContent = message;
        deadlineError.hidden = message === "";
        deadline.setAttribute("aria-invalid", String(message !== ""));
        return message === "";
    }

    checkboxes.forEach((checkbox) => {
        // First-load Demo choices are deliberately empty, including browser-restored checkbox state.
        checkbox.checked = false;if(!['snap','conners'].includes(checkbox.dataset.formId)){checkbox.disabled=true;checkbox.closest('article').title='題目與填答流程尚未整合';}
        checkbox.addEventListener("change", () => {
            feedback.hidden = true;
            invitationDemo.hidden = true;
            const items = updateSelection();
            if (formsGroup.getAttribute("aria-invalid") === "true") {
                setFormsError(items.length > 0 ? "" : "請至少選擇一個填答項目");
            }
        });
    });

    ["input", "change"].forEach((eventName) => {
        deadline.addEventListener(eventName, () => {
            feedback.hidden = true;
            invitationDemo.hidden = true;
            if (deadline.getAttribute("aria-invalid") === "true") validateDeadline();
        });
    });

    form.addEventListener("submit", (event) => {
        event.preventDefault();
        feedback.hidden = true;
        invitationDemo.hidden = true;
        const hasItems = updateSelection().length > 0;
        setFormsError(hasItems ? "" : "請至少選擇一個填答項目");
        const hasDeadline = validateDeadline();

        if (!hasItems) {
            checkboxes[0]?.focus();
            return;
        }
        if (!hasDeadline) {
            deadline.focus();
            return;
        }

        try { const added=SharedDemo.assign(getSelectedItems(),deadline.value); feedback.textContent=`已新增 ${added} 份共用示範任務，可在家長與教師端接續。`; }
        catch(error){feedback.textContent=error.message;feedback.hidden=false;return;}
        feedback.hidden = false;
        // Open the shared task records after fixture assignment.
        invitationDemo.hidden = false;
        window.location.assign("case-detail.html#shared-tasks");
    });

    updateSelection();
    // Enable confirmation only after the handler prevents native form submission.
    confirmButton.disabled = false;
    function setupFormal(form, route) {
        document.documentElement.dataset.caseSource = "api";
        const status = document.querySelector("#assignment-status");
        const summary = document.querySelector(".assign-case-summary");
        const group = form.querySelector("#assign-forms-group");
        const list = group.querySelector(".assign-form-list");
        const confirm = form.querySelector("#assign-confirm");
        const client = window.MedicalApi?.createClient();
        const caseId = route.caseId;
        const say = text => { status.textContent = text; status.hidden = false; };
        const element = (tag, text) => {
            const node = document.createElement(tag);
            if (text !== undefined) node.textContent = text;
            return node;
        };
        let versions = [], generation = 0, busy = false, uncertain = false;
        const manager = () => window.StaffAuth?.getCurrentUser()?.role === "CASE_MANAGER";
        const back = document.querySelector(".assign-back-nav a");
        const reload=element('button','重新載入問卷與任務');reload.type='button';reload.className='contact-secondary-button';status.after(reload);
        reload.addEventListener('click',()=>{if(!busy)void load();});
        list.replaceChildren();
        summary.querySelector(".assign-demo-note").remove();
        group.querySelector(".assign-list-head").remove();
        group.querySelector(".assign-selection-summary").remove();
        group.querySelector("#assign-selection-hint").textContent = "請選擇已發布的問卷版本及填答角色。";
        form.querySelector("#assign-invitation-demo").remove();
        const deadlinePanel = form.querySelector('[aria-labelledby="assign-deadline-title"]');
        const chooser = element("select");
        chooser.setAttribute("aria-label", "表單版本");
        chooser.className = "assign-date-control";
        list.append(chooser);
        const round = element("input");
        round.type = "number"; round.min = "1"; round.max = "2147483647"; round.step = "1"; round.value = "1";
        round.className = "assign-date-control";
        const required = element("input");
        required.type = "checkbox"; required.checked = true;
        const roundLabel = element("label", "指派輪次 "); roundLabel.append(round);
        const requiredLabel = element("label", " 必填 "); requiredLabel.prepend(required);
        const settings = element("div"); settings.className = "assign-deadline-field"; settings.append(roundLabel, requiredLabel);
        deadlinePanel.removeAttribute("aria-labelledby");
        deadlinePanel.replaceChildren(element("h2", "指派設定"), settings);
        const tasks = element("ul");
        summary.append(element("h3", "已指派問卷"), tasks);
        const renderTasks = items => tasks.replaceChildren(...(items.length ? items.map(item => element("li",
            [item.questionnaireTitle, item.respondentRole === "PARENT" ? "家長" : "教師",
                item.versionNumber, "第 " + item.assignmentRound + " 輪", item.isRequired?"必要":"非必要", item.taskStatus].join(" · "))) :
            [element("li", "尚無指派問卷。")]));
        function updateControls() {
            reload.disabled=busy;
            chooser.disabled = round.disabled = required.disabled = busy || !manager();
            confirm.disabled = busy || uncertain || !manager() || !chooser.value;
        }
        chooser.addEventListener("change", updateControls);
        function clear() {
            ++generation;
            form.hidden = summary.hidden = true;
            confirm.disabled = true;
            versions = [];
            chooser.replaceChildren();
            tasks.replaceChildren();
        }
        if (route.invalid || !window.MedicalApi?.uuid(caseId) || location.protocol !== "https:") {
            back.href = "cases.html?source=api";
            say("請從正式個案詳情與 HTTPS 網址開啟指派頁。");
            return;
        }
        back.href = form.querySelector(".assign-secondary-button").href = "case-detail.html?source=api&caseId=" + encodeURIComponent(caseId);
        async function load() {
            if(busy)return;
            clear();
            const request = generation;
            if (!manager()) { say("僅個管師可指派問卷。"); return; }
            say("正在載入問卷…");
            try {
                const [detail, available, existing] = await Promise.all([
                    client.caseDetail(caseId), client.questionnaireVersions(caseId), client.tasks(caseId)
                ]);
                if (request !== generation || !manager()) return;
                uncertain=false;versions = available;
                const prompt = element("option", "請選擇問卷"); prompt.value = "";
                chooser.replaceChildren(prompt, ...versions.map(version => {
                    const option = element("option", [version.questionnaireTitle,
                        version.respondentRole === "PARENT" ? "家長" : "教師", version.versionNumber].join(" · "));
                    option.value = version.questionnaireVersionId;
                    return option;
                }));
                const columns = summary.querySelectorAll("dd");
                [detail.childName, detail.caseCode, detail.caseStatus].forEach((text, index) => columns[index].textContent = text);
                renderTasks(existing);
                summary.hidden = form.hidden = false;
                if (!versions.length) say("目前沒有可指派的已發布問卷。");
                else status.hidden = true;
                updateControls();
            } catch (error) {
                if (request === generation) say(error.status === 403 ? "沒有指派權限。" : "無法載入個案或問卷。");
            }
        }
        form.addEventListener("submit", async event => {
            event.preventDefault();
            if (confirm.disabled || busy || uncertain || !manager()) return;
            const version = versions.find(item => item.questionnaireVersionId === chooser.value);
            const assignmentRound = round.valueAsNumber;
            if (!version || !round.validity.valid || !Number.isInteger(assignmentRound)) {
                say("請選擇問卷及有效輪次。"); return;
            }
            const request = generation;
            busy = true; updateControls();
            say("正在指派問卷…");
            let saved = false;
            try {
                await client.assignTask(caseId, { questionnaireVersionId: version.questionnaireVersionId,
                    respondentRole: version.respondentRole, assignmentRound, isRequired: required.checked });
                saved = true;
                if (request !== generation || !manager()) return;
                chooser.value = "";
                say("問卷已指派。");
                const existing = await client.tasks(caseId);
                if (request === generation && manager()) renderTasks(existing);
            } catch (error) {
                if (!saved && (!error.status || error.status >= 500)) uncertain = true;
                if (request !== generation) return;
                if (saved) say("問卷已指派，請重新載入以更新清單。");
                else if (uncertain) say("無法確認指派結果，請重新載入檢查清單後再操作。");
                else if (error.code === "ASSIGNMENT_EXISTS") say("同一問卷、角色與輪次已指派。");
                else if (error.status === 403) say("沒有指派權限。");
                else say("無法指派問卷，請確認問卷與個案狀態。");
            } finally {
                busy = false; updateControls();
            }
        });
        document.addEventListener("staff-authenticated", load);
        document.addEventListener("staff-permissions-changed", () => {
            clear(); say("請確認醫療登入狀態與指派權限後重新載入。");
        });
        window.addEventListener("pagehide", clear);
        if (window.StaffAuth) { void load(); return; }
        const script = document.createElement("script");
        script.src = "js/staff-auth.js";
        script.onerror = () => say("無法載入登入狀態。");
        document.head.append(script);
    }
})();
