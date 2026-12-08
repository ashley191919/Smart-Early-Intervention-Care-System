(() => {
    "use strict";
    window.MedicalCaseMode = window.MedicalCases?.route(location.search, window.MedicalApiConfig) || Object.freeze({ mode: "api", invalid: true });
    if (window.MedicalCaseMode.mode !== "api") return;
    document.documentElement.dataset.caseSource = "api";
    // Runs before the legacy Demo scripts and before StaffAuth can expose its protected area.
    const main = document.querySelector(".case-detail-content");
    if (main) {
        window.MedicalAssignmentTemplate=document.getElementById('detail-panel-assignments')?.cloneNode(true);
        window.MedicalTrackingTemplate = document.getElementById('detail-panel-tracking')?.cloneNode(true);
        window.MedicalTrackingTemplate?.querySelectorAll('.detail-demo-note').forEach(note=>{if(/Demo/.test(note.textContent))note.remove();});
        document.querySelectorAll('dialog .detail-demo-note').forEach(note=>{if(/Demo/.test(note.textContent))note.remove();});
        main.replaceChildren();
    }
    if (main) document.querySelectorAll("dialog").forEach(dialog => { if(!['assignment-modal','assignment-confirm-modal','contact-modal','appointment-modal','appointment-cancel-modal','case-todo-modal','case-todo-confirm-modal'].includes(dialog.id))dialog.remove(); });
    document.querySelectorAll('a[href="cases.html"]').forEach(link => { link.href = "cases.html?source=api"; });
    // API creation stays on the same authenticated source; role visibility is owned by StaffAuth.
    document.querySelectorAll('a[href="case-create.html"]').forEach(link => { link.href = "case-create.html?source=api"; link.hidden = true; });
})();
