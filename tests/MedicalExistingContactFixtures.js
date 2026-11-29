// Isolated synthetic transport; never imported by the production Host or product HTML.
(function (root, factory) {
    if (typeof module === "object" && module.exports) module.exports = factory(
        require("../EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js"));
    else root.UC02ContactFixtures = factory(root.MedicalCaseCreateDraft);
})(typeof window === "undefined" ? globalThis : window, function (draft) {
    "use strict";
    const session = { userId: "10000000-0000-4000-8000-000000000007", role: "CASE_MANAGER" };
    const initial = Array.from({ length: 23 }, (_, index) => ({
        guardianId: `20000000-0000-4000-8000-${String(index + 1).padStart(12, "0")}`,
        displayName: `合成聯絡人 ${String(index + 1).padStart(2, "0")}`,
        phone: "0980" + String(index + 1).padStart(6, "0"), email: index % 3 ? `contact${index + 1}@example.invalid` : null,
        revision: index % 2
    }));
    const form = { childName: "合成孩子", gender: "male", birthDate: "2022-01-01", nationalId: "A123456789",
        address: "", contactName: "合成新聯絡人", relationship: "mother", phone: "0912000000", email: "" };
    function createFixture({ scenario = "normal", canCreate = () => true, actor = session, pending } = {}) {
        const contacts = initial.map(row => ({ ...row })), cases = [], calls = [], navigations = [];
        let failed = false;
        const response = (status, body) => new Response(JSON.stringify(body), { status,
            headers: status === 201 ? { Location: "/api/cases/" + body.caseId } : {} });
        const transport = async (route, options = {}) => {
            const method = options.method || "GET";
            calls.push({ route, method, body: options.body && JSON.parse(options.body) });
            if (!actor) return response(401, { code: "UNAUTHENTICATED" });
            if (actor.role !== "CASE_MANAGER" || !canCreate()) return response(403, { code: "FORBIDDEN" });
            const page = route.match(/^\/api\/guardians\?page=(\d+)&pageSize=(\d+)$/);
            if (page) {
                if (scenario === "query-failure") return response(503, { code: "SERVICE_UNAVAILABLE" });
                if (scenario === "invalid-response") return response(200, [{ ...contacts[0], revision: null }]);
                const start = (Number(page[1]) - 1) * Number(page[2]);
                return response(200, scenario === "empty" ? [] : contacts.slice(start, start + Number(page[2])));
            }
            if (route === "/api/cases" && method === "POST") {
                if (pending) await pending;
                if (scenario === "network") throw new Error("synthetic disconnect");
                if (scenario === "unavailable") return response(503, { code: "SERVICE_UNAVAILABLE" });
                if (scenario === "expired") return response(401, { code: "UNAUTHENTICATED" });
                if (scenario === "csrf") return response(403, { code: "CSRF_VALIDATION_FAILED" });
                if (scenario === "validation") return response(400, { title: "Validation failed", status: 400, errors: { PrimaryContact: ["Synthetic validation"] } });
                if (scenario === "data-conflict") return response(409, { code: "DATA_CONFLICT" });
                const payload = JSON.parse(options.body);
                let contact;
                if (payload.existingPrimaryContact) {
                    const selected = payload.existingPrimaryContact;
                    contact = contacts.find(row => row.guardianId === selected.guardianId);
                    if (scenario === "missing" && !failed) { failed = true; if (contact) contacts.splice(contacts.indexOf(contact), 1); return response(404, { code: "GUARDIAN_NOT_FOUND" }); }
                    if (!contact) return response(404, { code: "GUARDIAN_NOT_FOUND" });
                    if (scenario === "stale" && !failed) { failed = true; contact.revision++; }
                    if (contact.revision !== selected.revision) return response(409, { code: "REVISION_CONFLICT" });
                    contact = { ...contact, relationship: selected.relationship };
                } else {
                    if (scenario === "duplicate" || contacts.some(row => row.phone === payload.primaryContact.phone))
                        return response(409, { code: "CONTACT_ALREADY_EXISTS" });
                    contact = { ...payload.primaryContact, guardianId: "20000000-0000-4000-8000-" + String(contacts.length + 1).padStart(12, "0"), revision: 0 };
                    contacts.push(draft.guardianDto(contact));
                }
                const row = { ...payload, caseId: "30000000-0000-4000-8000-" + String(cases.length + 1).padStart(12, "0"),
                    caseCode: "CASE-SYNTHETIC-" + (cases.length + 1), caseStatus: "NEW", revision: 0,
                    createdAtUtc: "2026-11-30T00:00:00Z", updatedAtUtc: "2026-11-30T00:00:00Z",
                    primaryContact: { ...contact, isPrimaryContact: true, linkStatus: "ACTIVE" } };
                delete row.existingPrimaryContact;
                cases.push(row); return response(201, row);
            }
            if (route === "/api/cases?page=1&pageSize=20") return response(200, cases.map(row => ({ ...row, primaryContact: null })));
            const row = cases.find(row => route === "/api/cases/" + row.caseId);
            if (row) return response(200, row);
            return response(404, { code: "CASE_NOT_FOUND" });
        };
        const client = draft.createPreparationClient({ cookieFetch: transport, adapter: draft.createContractAdapter(), source: "api", origin: "https://uc02.invalid" });
        const makeSubmission = () => draft.createSubmission({ client, getSession: () => actor, canCreate,
            navigate: href => navigations.push(href), today: () => "2026-11-30" });
        const flow = makeSubmission();
        return { client, flow, makeSubmission, calls, navigations, contacts, cases, form: { ...form } };
    }
    return { createFixture, initial, form, session };
});
