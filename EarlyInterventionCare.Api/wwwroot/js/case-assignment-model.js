(function (root, factory) {
    const model = factory();
    if (typeof module === "object" && module.exports) module.exports = model;
    else root.CaseAssignmentModel = model;
})(typeof window === "undefined" ? globalThis : window, function () {
    "use strict";
    function createStore({ mode, getRole, people, initialByCase }) {
        // This is a Demo-only state machine, never a production authorization service.
        const check = () => {
            if (mode !== "demo" || getRole() !== "CASE_MANAGER") throw new Error("ASSIGNMENT_UNAVAILABLE");
        };
        check();
        const directory = new Map(people.map(person => [person.id, Object.freeze({ ...person })]));
        if (directory.size !== people.length || people.some(person => !person.id || !["DOCTOR", "THERAPIST"].includes(person.category))) throw new Error("INVALID_DIRECTORY");
        const assignments = new Map(Object.entries(initialByCase).map(([id, values]) => [id, new Set(values)]));
        for (const values of assignments.values()) for (const id of values) if (!directory.has(id)) throw new Error("UNKNOWN_PERSON");
        const current = caseId => {
            check();
            if (!assignments.has(caseId)) throw new Error("UNKNOWN_DEMO_CASE");
            return assignments.get(caseId);
        };
        const selectedRows = ids => [...directory.values()].filter(person => ids.has(person.id)).map(person => ({ ...person }));
        function rows(caseId) { return selectedRows(current(caseId)); }
        function stats(caseId) {
            const values = rows(caseId);
            return { total: values.length, doctors: values.filter(person => person.category === "DOCTOR").length,
                therapists: values.filter(person => person.category === "THERAPIST").length };
        }
        function begin(caseId) {
            const selected = new Set(current(caseId));
            let closed = false;
            const verify = () => { current(caseId); if (closed) throw new Error("EDIT_CLOSED"); };
            return Object.freeze({
                options(query = "") {
                    verify();
                    const term = query.trim().toLocaleLowerCase();
                    return [...directory.values()].filter(person => (person.name + person.specialty).toLocaleLowerCase().includes(term))
                        .map(person => ({ ...person, selected: selected.has(person.id) }));
                },
                select(id, value) {
                    verify(); if (!directory.has(id) || typeof value !== "boolean") throw new Error("UNKNOWN_PERSON");
                    if (value) selected.add(id); else selected.delete(id);
                },
                count() { verify(); return selected.size; },
                removed() { verify(); return selectedRows(new Set([...current(caseId)].filter(id => !selected.has(id)))); },
                save({ confirmRemoval = false } = {}) {
                    verify();
                    if (this.removed().length && !confirmRemoval) throw new Error("REMOVAL_CONFIRMATION_REQUIRED");
                    assignments.set(caseId, new Set(selected)); closed = true;
                    return rows(caseId);
                },
                cancel() { verify(); closed = true; }
            });
        }
        function remove(caseId, id, { confirmed = false } = {}) {
            const values = current(caseId);
            if (!confirmed) throw new Error("REMOVAL_CONFIRMATION_REQUIRED");
            if (!values.has(id)) throw new Error("NOT_ASSIGNED");
            values.delete(id);
        }
        return Object.freeze({ rows, stats, begin, remove });
    }
    return Object.freeze({ createStore });
});
