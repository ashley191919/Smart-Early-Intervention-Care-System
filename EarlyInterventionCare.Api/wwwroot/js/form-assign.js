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
    function setupFormal(form,route){
        const back=document.querySelector('.assign-back-nav a');
        if(route.invalid||!window.MedicalApi.uuid(route.caseId)||location.protocol!=='https:'){
            const status=document.getElementById('assignment-status');status.hidden=false;status.textContent='請從正式個案詳情與 HTTPS 網址開啟指派頁。';back.href='cases.html?source=api';return;
        }
        let generation=0;
        const getContext=()=>{const user=window.StaffAuth?.getCurrentUser();return user?{caseId:route.caseId,sessionKey:user.userId+':'+generation,role:user.role,permissions:user.permissions}:null;};
        document.addEventListener('staff-permissions-changed',()=>generation++);
        back.href=form.querySelector('.assign-secondary-button').href='case-detail.html?source=api&caseId='+encodeURIComponent(route.caseId)+'&tab=forms';
        window.MedicalAssessmentRoundsController.attach(form,{getContext,client:window.MedicalAssessmentRounds.createClient({
            apiClient:window.MedicalApi.createClient(),cookieFetch:(...args)=>window.StaffAuth.cookieFetch(...args)})});
    }
})();
