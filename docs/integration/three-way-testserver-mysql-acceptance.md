# Three-way integration acceptance

TestServer against isolated MySQL passed 62 checks with zero failures. The main run passed 55 checks. A new process and DbContext passed seven persistence checks.

## Fixed sources

| Source | Commit |
| --- | --- |
| 07 medical frontend | `8c45deb4fd927ae01d3133aea4535467387dc7e5` |
| 11 parent contract fixes | `f6042779354c9066c8bbeedbba5d7305abbcc1d9` |
| 16 shared backend and schema | `951f5926e44950024b01003813e28731f39265b9` |

The candidate uses branch `codex/16-three-way-integration`. The shared CasesController supplies the Case and Guardian routes. The shared Program.cs, EF model and seven migrations were preserved. Dashboard statistics, reminders and automatic Task completion requests remain outside the API-mode scope.

## Environment and data

- ASP.NET Core TestServer 8.0.31 used in-process requests with the `https://localhost` request scheme and process-local Data Protection keys.
- Actual product controllers, services, EF Core and a new MySQL 8.0.46 instance were exercised. The isolated instance used `127.0.0.1:33376` and schema `earlycare_parent_acceptance_three_way`. Process, listener, PID file, UUID and data directory were confirmed. Shutdown was verified and the test port released. Shared listeners remained on their original PIDs.
- The seven migration IDs in MySQL matched the candidate in order. The last ID was `20261130160053_AddParentMvpPersistence`.
- Final counts were one Case, one Guardian, one CaseGuardian link, one PARENT Task and one Response. A new process read those records and confirmed the submitted Task and the Response backing the receipt. Idempotent replay returned the original receipt and left one Response.

## Product API and fixture boundary

| Used | Scope |
| --- | --- |
| Product API | Staff login and CSRF, Case and Guardian creation, Invitation issuance, parent OTP request and verification, Binding, Consent, questionnaire and Draft, Submit, Receipt, scoped medical result, logout and denial cases. |
| Synthetic fixture | Organizations and users, Consent document version, questionnaire and version, and a PARENT Task associated with the Case returned by the create API. OTP delivery was confined to the test process. |

The test harness seeded the PARENT Task directly. Formal medical Task assignment remains outside this acceptance.

## Remaining HTTPS and browser acceptance

Verify real TLS handshake and certificate trust, reverse proxy Scheme, Host and Origin handling, browser enforcement of Secure and SameSite, and cross-device browser login and logout in a separate HTTPS candidate environment. TestServer verified the server-side authentication, Cookie attributes and CSRF behavior for the in-process request pipeline. The shared HTTPS deployment was outside this run.

## Recorded checks

### Main run

- PASS — MySQL migration history matches all seven migration IDs
- PASS — medical password and organizationCode login expected=200 actual=200
- PASS — Staff Session JSON has no bearer token
- PASS — Staff Cookie security attributes
- PASS — issue antiforgery token expected=200 actual=200
- PASS — official Case and Guardian creation expected=201 actual=201
- PASS — Case creation Location
- PASS — fixture seeds PARENT Task for API-created Case
- PASS — anonymous parent denied expected=401 actual=401
- PASS — generic password JWT cannot impersonate Email OTP expected=401 actual=401
- PASS — foreign Origin is rejected expected=403 actual=403
- PASS — OTP request model rejects missing values without HTTP 503 expected=400 actual=400
- PASS — persisted OTP challenge expected=200 actual=200
- PASS — wrong OTP denied expected=401 actual=401
- PASS — Email OTP login uses persisted User expected=200 actual=200
- PASS — OTP replay denied expected=401 actual=401
- PASS — unbound parent sees empty children list
- PASS — medical creates a per-child synthetic invitation expected=200 actual=200
- PASS — wrong invitation denied expected=404 actual=404
- PASS — per-child binding persists expected=200 actual=200
- PASS — invitation replay denied expected=404 actual=404
- PASS — child data requires consent expected=403 actual=403
- PASS — consent bootstrap expected=200 actual=200
- PASS — consent bootstrap reveals no child name
- PASS — consent with teacher refusal persists expected=200 actual=200
- PASS — consented child list expected=200 actual=200
- PASS — assigned task list expected=200 actual=200
- PASS — fixed version definition expected=200 actual=200
- PASS — unknown task masked expected=404 actual=404
- PASS — noncanonical revision rejected: 00
- PASS — noncanonical revision rejected: 01
- PASS — noncanonical revision rejected: +0
- PASS — noncanonical revision rejected:  0
- PASS — draft saved to real MySQL expected=200 actual=200
- PASS — stale draft revision denied expected=409 actual=409
- PASS — draft reload through API expected=200 actual=200
- PASS — reloaded draft contains saved answer
- PASS — fresh DbContext reads author relationship and revision
- PASS — changed Email invalidates old verification expected=403 actual=403
- PASS — unknown draft author is masked expected=404 actual=404
- PASS — submit commits Response and Task expected=200 actual=200
- PASS — successful replay ignores stale revision expected=200 actual=200
- PASS — replay returns original receipt
- PASS — same key changed relationship denied expected=409 actual=409
- PASS — authorized history receipt expected=200 actual=200
- PASS — fresh DbContext reads committed Task state alongside Response
- PASS — cross-author masking precedes submitted state expected=404 actual=404
- PASS — medical reads persisted parent answers expected=200 actual=200
- PASS — foreign medical cannot read answers expected=404 actual=404
- PASS — revoked binding denies receipt expected=404 actual=404
- PASS — missing CSRF rejected expected=403 actual=403
- PASS — wrong CSRF rejected expected=403 actual=403
- PASS — logout deletes Staff Cookie expected=204 actual=204
- PASS — logged-out Cookie session rejected expected=401 actual=401
- PASS — replay and rejected requests preserve exactly one stored Response

### New process

- PASS — MySQL migration history matches all seven migration IDs
- PASS — new process reads trusted author, relationship and answers from MySQL
- PASS — new process reads submitted task state
- PASS — restart reads one Case
- PASS — restart reads one Guardian
- PASS — restart reads one CaseGuardian
- PASS — restart reads one Response backing the receipt
