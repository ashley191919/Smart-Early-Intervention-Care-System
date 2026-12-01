(function (root, factory) {
    if (typeof module === "object" && module.exports) module.exports = factory;
    else root.createCaseAssignmentDemoData = factory;
})(typeof window === "undefined" ? globalThis : window, function () {
    "use strict";
    // Fictional people, loaded only by the Demo view. Each page gets fresh memory.
    return {
        people: [
            { id: "DEMO-STAFF-001", name: "王醫師", category: "DOCTOR", specialty: "醫師" },
            { id: "DEMO-STAFF-002", name: "李醫師", category: "DOCTOR", specialty: "醫師" },
            { id: "DEMO-STAFF-003", name: "陳治療師", category: "THERAPIST", specialty: "職能治療師" },
            { id: "DEMO-STAFF-004", name: "林治療師", category: "THERAPIST", specialty: "語言治療師" },
            { id: "DEMO-STAFF-005", name: "張治療師", category: "THERAPIST", specialty: "物理治療師" }
        ],
        initialByCase: { "DEMO-001": ["DEMO-STAFF-001", "DEMO-STAFF-003", "DEMO-STAFF-004"], "DEMO-024": [] }
    };
});
