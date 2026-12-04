(() => {
    "use strict";
    const trigger = document.getElementById("open-staff-faq");
    const dialog = document.getElementById("staff-faq-dialog");
    if (!trigger || !dialog) return;
    trigger.addEventListener("click", () => { if (!dialog.open) dialog.showModal(); });
    ["close-staff-faq", "staff-faq-done"].forEach(id => {
        document.getElementById(id).addEventListener("click", () => dialog.close());
    });
    // Keep Tab/Shift+Tab inside the modal rather than moving into browser chrome.
    dialog.addEventListener("keydown", event => {
        if (event.key !== "Tab") return;
        const first = document.getElementById("close-staff-faq");
        const last = document.getElementById("staff-faq-done");
        if (event.shiftKey && document.activeElement === first) {
            event.preventDefault(); last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
            event.preventDefault(); first.focus();
        }
    });
    // Native modal dialog provides Escape dismissal.
    dialog.addEventListener("close", () => trigger.focus({ preventScroll: true }));
})();
