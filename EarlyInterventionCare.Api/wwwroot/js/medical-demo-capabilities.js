(function (root, factory) {
    const model = factory();
    if (typeof module === "object" && module.exports) module.exports = model;
    else root.MedicalDemoCapabilities = model;
})(typeof window === "undefined" ? globalThis : window, function () {
    "use strict";
    // Candidate UI capabilities, never production Permission names or Case Scope grants.
    const common = ["case.list", "case.read", "questionnaire.progress", "questionnaire.result", "questionnaire.download"];
    const manager = [...common, "case.create", "case.edit", "tracking.read", "contact.create", "appointment.write", "todo.write", "assignment.read", "assignment.manage"];
    const caseScoped = new Set([...common.filter(x => x !== "case.list"), ...manager.filter(x => !["case.list", "case.create"].includes(x))]);
    function createContext({ isolated = false, mode, actor, organizationId, cases = [], assignments = {}, people = [] } = {}) {
        const active = isolated === true && mode === "demo";
        const person = typeof organizationId === "string" && organizationId && actor && typeof actor.id === "string" && actor.id && actor.organizationId === organizationId && actor.active === true &&
            ["CASE_MANAGER", "MEDICAL_STAFF"].includes(actor.role) ? Object.freeze({ ...actor }) : null;
        const records = cases.map(row => Object.freeze({ ...row }));
        const byId = new Map(records.map(row => [row.id, row]));
        const assigned = new Map(Object.entries(assignments).map(([id, ids]) => [id, new Set(ids)]));
        const evaluatorIds = new Set(people.filter(p => ["DOCTOR", "THERAPIST"].includes(p.category)).map(p => p.id));
        const eligible = person?.role === "CASE_MANAGER" || person?.qualified === true;
        const capabilities = new Set(person?.role === "CASE_MANAGER" ? manager : eligible ? common : []);
        function owns(caseId) {
            const row = byId.get(caseId);
            return Boolean(active && person && eligible && row?.organizationId === organizationId &&
                (person.role === "CASE_MANAGER" || assigned.get(caseId)?.has(person.id)));
        }
        function can(capability, caseId) {
            if (!active || !person || !eligible || !capabilities.has(capability)) return false;
            return !caseScoped.has(capability) || owns(caseId);
        }
        function requireCapability(capability, caseId) {
            if (!can(capability, caseId)) throw new Error("DEMO_CAPABILITY_DENIED");
        }
        function run(capability, caseId, operation) {
            requireCapability(capability, caseId);
            return operation();
        }
        return Object.freeze({ active, actor: person, can, owns, require: requireCapability, run,
            list: () => can("case.list") ? records.filter(row => owns(row.id)).map(row => ({ ...row })) : [],
            assignmentData: () => {
                if (!active || !person || !capabilities.has("assignment.read")) throw new Error("DEMO_CAPABILITY_DENIED");
                return { initialByCase: Object.fromEntries([...assigned].filter(([id]) => owns(id)).map(([id, values]) => [id, [...values]])) };
            },
            // Same-page memory only; page navigation deliberately reloads the fixture.
            replaceAssignments(caseId, ids) {
                requireCapability("assignment.manage", caseId);
                if (!Array.isArray(ids) || ids.some(id => !evaluatorIds.has(id)) || new Set(ids).size !== ids.length)
                    throw new Error("INVALID_DEMO_ASSIGNMENTS");
                assigned.set(caseId, new Set(ids));
            }
        });
    }
    return Object.freeze({ createContext });
});
