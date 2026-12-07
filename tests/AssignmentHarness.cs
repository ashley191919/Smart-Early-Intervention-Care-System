using System.Security.Claims;
using System.Text.Json;
using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.DTOs.Assignments;
using EarlyInterventionCare.Api.Services.Assignments;
using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

// Synthetic core + serialized in-memory transaction tests only. No Host, secrets, sockets or MySQL.
int checks = 0, scenarios = 0, failures = 0;
void Check(bool value, string label) { checks++; if (!value) throw new Exception(label); }
async Task Expect(Func<Task> work, string code, int status)
{
    try { await work(); }
    catch (AssignmentOperationException ex) { Check(ex.Code == code && ex.Status == status, code + " / " + ex.Code); return; }
    throw new Exception("Expected " + code);
}
async Task Test(string name, Func<Task> work)
{
    scenarios++;
    try { await work(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
ClaimsPrincipal Manager() => AssignmentIds.Principal();
ReplaceAssignmentsRequest Set(uint revision, params Guid[] ids) => new(ids, revision);
string State(AssignmentFixture f) => JsonSerializer.Serialize(f.Store.Peek(AssignmentIds.Case));

await Test("empty revision 0, no-op and first nonempty revision 1", async () =>
{
    var f = new AssignmentFixture(); var empty = await f.Service.GetAsync(Manager(), AssignmentIds.Case);
    Check(empty.Revision == 0 && empty.Current.Count == 0 && empty.History.Count == 0, "initial empty");
    var noop = await f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0));
    Check(noop.Revision == 0 && f.Store.Commits == 0 && f.Store.Stages == 0, "empty no-op does not initialize/write");
    var created = await f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0, AssignmentIds.Doctor, AssignmentIds.Therapist));
    Check(created.Revision == 1 && created.Current.Count == 2 && created.History.Count == 2, "first revision and multiple evaluators");
    Check(created.History.All(r => r.AssignmentId != Guid.Empty && r.AssignedByUserId == AssignmentIds.Manager && r.AssignedRevision == 1 && r.AssignedAtUtc.Kind == DateTimeKind.Utc && r.AssignedAtUtc.Ticks % 10 == 0), "server audit IDs UTC microseconds");
    Check(created.History[0].AssignmentId != created.History[1].AssignmentId, "unique UUIDs");
    var before = State(f);
    var same = await f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1, AssignmentIds.Therapist, AssignmentIds.Doctor));
    Check(same.Revision == 1 && State(f) == before && f.Store.Commits == 1, "reordered no-op retains audit/identity/revision");
    await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0, AssignmentIds.Doctor, AssignmentIds.Therapist)), "REVISION_CONFLICT", 409);
});
await Test("retain unchanged, revoke, reassign with new ID and preserve history", async () =>
{
    var f = new AssignmentFixture(); var initial = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    var doctor = initial.Current.Single();
    var two = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Therapist, 1);
    Check(two.Current.Single(r => r.EvaluatorUserId == AssignmentIds.Doctor) == doctor, "unchanged interval retained");
    Check(await f.Service.HasActiveAssignmentAsync(AssignmentIds.Principal(AssignmentIds.Doctor), AssignmentIds.Case), "active evaluator membership");
    var revoked = await f.Service.RevokeAsync(Manager(), AssignmentIds.Case, doctor.AssignmentId, 2);
    var old = revoked.History.Single(r => r.AssignmentId == doctor.AssignmentId);
    Check(revoked.Revision == 3 && old.RevokedRevision == 3 && old.RevokedByUserId == AssignmentIds.Manager && old.RevokedAtUtc >= old.AssignedAtUtc, "revoke audit");
    Check(!await f.Service.HasActiveAssignmentAsync(AssignmentIds.Principal(AssignmentIds.Doctor), AssignmentIds.Case), "revoked membership false");
    await Expect(() => f.Service.RevokeAsync(Manager(), AssignmentIds.Case, doctor.AssignmentId, 3), "ASSIGNMENT_NOT_ACTIVE", 409);
    var again = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 3);
    Check(again.Current.Single(r => r.EvaluatorUserId == AssignmentIds.Doctor).AssignmentId != doctor.AssignmentId && again.History.Count == 3, "new interval after reassignment");
    var all = await f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(4));
    Check(all.Revision == 5 && all.Current.Count == 0 && all.History.All(r => r.RevokedAtUtc != null), "remove all retains every interval");
    Check((await f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(5))).Revision == 5, "empty no-op after history");
});
await Test("candidate scope, trusted qualification, name/specialty search and pagination", async () =>
{
    var f = new AssignmentFixture(); var rows = await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case);
    Check(rows.Count == 2 && rows.All(r => r.UserId == AssignmentIds.Doctor || r.UserId == AssignmentIds.Therapist), "exclude inactive/foreign/unqualified");
    Check((await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, " 語言 ")).Single().UserId == AssignmentIds.Therapist, "Chinese specialty search");
    Check((await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, "王")).Single().UserId == AssignmentIds.Doctor, "name search");
    Check((await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, "doctor")).Single().UserId == AssignmentIds.Doctor, "professional type is data, not role");
    var first = await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, page: 1, pageSize: 1);
    var second = await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, page: 2, pageSize: 1);
    Check(first.Single() == rows[0] && second.Single() == rows[1], "filter/sort before pagination");
    Check((await f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, "不存在")).Count == 0, "empty query");
    foreach (var page in new[] { 0, -1, 100001 }) await Expect(() => f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, page: page), "INVALID_INPUT", 400);
    foreach (var size in new[] { 0, 101 }) await Expect(() => f.Service.CandidatesAsync(Manager(), AssignmentIds.Case, pageSize: size), "INVALID_INPUT", 400);
});
await Test("input IDs/revision and unknown JSON audit fields", async () =>
{
    var f = new AssignmentFixture();
    foreach (var input in new ReplaceAssignmentsRequest?[] { null, new(null, 0), new([], null), new([Guid.Empty], 0) })
        await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, input), "INVALID_INPUT", 400);
    await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0, AssignmentIds.Doctor, AssignmentIds.Doctor)), "DUPLICATE_EVALUATOR", 400);
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, Guid.Empty, 0), "INVALID_INPUT", 400);
    await Expect(() => f.Service.RevokeAsync(Manager(), AssignmentIds.Case, Guid.Empty, 0), "INVALID_INPUT", 400);
    await Expect(() => f.Service.GetAsync(Manager(), Guid.Empty), "INVALID_INPUT", 400);
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    try { JsonSerializer.Deserialize<ReplaceAssignmentsRequest>("{\"evaluatorUserIds\":[],\"expectedRevision\":0,\"actorUserId\":\"forged\"}", options); throw new Exception("Expected JSON rejection"); }
    catch (JsonException) { Check(true, "server-owned/unknown fields rejected"); }
    Check(f.Store.Commits == 0 && f.Store.Stages == 0, "invalid input never stages");
});
await Test("unauthenticated, malformed and ambiguous principals", async () =>
{
    var f = new AssignmentFixture();
    foreach (var principal in new[] { new ClaimsPrincipal(), new(new ClaimsIdentity([new Claim("userId", AssignmentIds.Manager.ToString())])),
        new(new ClaimsIdentity([new Claim("sub", AssignmentIds.Manager.ToString())], "test")),
        new(new ClaimsIdentity([new Claim("userId", "bad")], "test")),
        new(new ClaimsIdentity([new Claim("userId", Guid.Empty.ToString())], "test")),
        new(new ClaimsIdentity([new Claim("userId", AssignmentIds.Manager.ToString()), new Claim("userId", AssignmentIds.Manager.ToString())], "test")) })
        await Expect(() => f.Service.GetAsync(principal, AssignmentIds.Case), "UNAUTHENTICATED", 401);
    var multiple = new ClaimsPrincipal(new[] { new ClaimsIdentity([new Claim("userId", AssignmentIds.Manager.ToString())], "one"), new ClaimsIdentity([new Claim("userId", AssignmentIds.Manager.ToString())], "two") });
    await Expect(() => f.Service.GetAsync(multiple, AssignmentIds.Case), "UNAUTHENTICATED", 401);
    Check(f.Access.Reads == 0, "invalid principal does not consult authority or Store");
});
await Test("only qualified current DB manager with write Permission can manage", async () =>
{
    foreach (var role in new[] { "MEDICAL_STAFF", "PARENT", "TEACHER", "ADMIN", "DOCTOR", "THERAPIST" })
    {
        var f = new AssignmentFixture(); f.Access.Actors[AssignmentIds.Manager] = f.Access.Actors[AssignmentIds.Manager] with { Role = role };
        await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "FORBIDDEN", 403);
        Check(f.Store.Opens == 0, "forged manager claim cannot override current role");
    }
    var g = new AssignmentFixture(); g.Access.Actors[AssignmentIds.Manager] = g.Access.Actors[AssignmentIds.Manager] with { ManagerQualified = false };
    await Expect(() => g.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "FORBIDDEN", 403);
    var readOnly = new AssignmentFixture(); readOnly.Permissions.Manage = false;
    Check((await readOnly.Service.GetAsync(Manager(), AssignmentIds.Case)).Revision == 0, "read granted");
    await Expect(() => readOnly.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "FORBIDDEN", 403);
    var writeOnly = new AssignmentFixture(); writeOnly.Permissions.Read = false;
    await Expect(() => writeOnly.Service.GetAsync(Manager(), AssignmentIds.Case), "FORBIDDEN", 403);
    Check((await writeOnly.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0)).Revision == 1, "operation-specific manage grant");
    var spoof = new AssignmentFixture();
    Check((await spoof.Service.AddAsync(AssignmentIds.Principal(roleClaim: "PARENT"), AssignmentIds.Case, AssignmentIds.Doctor, 0)).Revision == 1, "current authority, not stale role/org claims");
});
await Test("inactive/missing accounts, inactive organization and corrupt authority fail closed", async () =>
{
    foreach (var kind in new[] { "user", "organization", "missing" })
    {
        var f = new AssignmentFixture(); var actor = f.Access.Actors[AssignmentIds.Manager];
        if (kind == "missing") f.Access.Actors.Remove(actor.UserId);
        else f.Access.Actors[actor.UserId] = kind == "user" ? actor with { UserActive = false } : actor with { OrganizationActive = false };
        await Expect(() => f.Service.GetAsync(Manager(), AssignmentIds.Case), "UNAUTHENTICATED", 401);
    }
    foreach (var corrupt in new Func<AssignmentAccessContext, AssignmentAccessContext>[] { c => c with { CaseId = AssignmentIds.Case2 }, c => c with { Actor = c.Actor with { UserId = AssignmentIds.Manager2 } }, c => c with { Actor = c.Actor with { OrganizationId = Guid.Empty } } })
    {
        var f = new AssignmentFixture(); f.Access.Corrupt = corrupt;
        await Expect(() => f.Service.GetAsync(Manager(), AssignmentIds.Case), "AUTHORIZATION_UNAVAILABLE", 503);
    }
});
await Test("cross-organization and absent Cases use the same safe response", async () =>
{
    var f = new AssignmentFixture();
    foreach (var id in new[] { AssignmentIds.ForeignCase, Guid.NewGuid() })
    {
        await Expect(() => f.Service.GetAsync(Manager(), id), "CASE_NOT_FOUND", 404);
        await Expect(() => f.Service.ReplaceAsync(Manager(), id, Set(0, AssignmentIds.Doctor)), "CASE_NOT_FOUND", 404);
    }
    Check(f.Store.Opens == 0, "no cross-case transaction");
    Check((await f.Service.GetAsync(Manager(), AssignmentIds.Case2)).Current.Count == 0, "other authorized Case remains independent");
});
foreach (var target in new[] { AssignmentIds.Foreign, AssignmentIds.Inactive, AssignmentIds.Unqualified, Guid.Empty })
    await Test("reject invalid evaluator " + target, async () =>
    {
        var f = new AssignmentFixture(); var before = State(f);
        await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0, AssignmentIds.Doctor, target)), target == Guid.Empty ? "INVALID_INPUT" : "INVALID_EVALUATOR", 400);
        Check(State(f) == before && f.Store.Stages == 0, "all targets validated before staging");
    });
await Test("missing evaluator, wrong role, inactive personnel org and incomplete trusted data", async () =>
{
    await Expect(() => new AssignmentFixture().Service.AddAsync(Manager(), AssignmentIds.Case, Guid.NewGuid(), 0), "INVALID_EVALUATOR", 400);
    foreach (var mutate in new Func<AssignmentPersonnel, AssignmentPersonnel>[] { p => p with { Role = "CASE_MANAGER" }, p => p with { OrganizationActive = false }, p => p with { DisplayName = " " }, p => p with { ProfessionalType = "" }, p => p with { Specialty = "" } })
    {
        var f = new AssignmentFixture(); f.Directory.People[0] = mutate(f.Directory.People[0]);
        await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "INVALID_EVALUATOR", 400);
    }
});
await Test("duplicate add, stale revoke and wrong-Case assignment ID", async () =>
{
    var f = new AssignmentFixture(); var one = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0); var before = State(f);
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 1), "ALREADY_ASSIGNED", 409);
    await Expect(() => f.Service.RevokeAsync(Manager(), AssignmentIds.Case, one.Current[0].AssignmentId, 0), "REVISION_CONFLICT", 409);
    await Expect(() => f.Service.RevokeAsync(Manager(), AssignmentIds.Case2, one.Current[0].AssignmentId, 0), "ASSIGNMENT_NOT_FOUND", 404);
    Check(State(f) == before && (await f.Service.GetAsync(Manager(), AssignmentIds.Case2)).Revision == 0, "wrong case/id cannot mutate");
});
await Test("two managers overlap; old Revision cannot overwrite a committed replacement", async () =>
{
    var f = new AssignmentFixture(); await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    f.Store.CommitEntered = entered; f.Store.CommitRelease = release.Task;
    var first = f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1, AssignmentIds.Doctor, AssignmentIds.Therapist));
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    var second = f.Service.ReplaceAsync(AssignmentIds.Principal(AssignmentIds.Manager2), AssignmentIds.Case, Set(1));
    Check(!second.IsCompleted, "second writer waits on fake per-Case transaction gate");
    release.SetResult(true); Check((await first).Revision == 2, "first commits");
    await Expect(() => second, "REVISION_CONFLICT", 409);
    Check(f.Store.Peek(AssignmentIds.Case).Revision == 2 && f.Store.Peek(AssignmentIds.Case).History.Count == 2, "loser leaves no history/revision changes");
});
await Test("concurrent duplicate first additions leave one effective assignment", async () =>
{
    var f = new AssignmentFixture();
    async Task<string> Attempt(Guid id) { try { await f.Service.AddAsync(AssignmentIds.Principal(id), AssignmentIds.Case, AssignmentIds.Doctor, 0); return "OK"; } catch (AssignmentOperationException ex) { return ex.Code; } }
    var result = await Task.WhenAll(Task.Run(() => Attempt(AssignmentIds.Manager)), Task.Run(() => Attempt(AssignmentIds.Manager2)));
    Check(result.Count(x => x == "OK") == 1 && result.Count(x => x == "REVISION_CONFLICT") == 1, "one winner");
    Check(f.Store.Peek(AssignmentIds.Case).History.Count == 1 && f.Store.Commits == 1, "no duplicate interval");
});
foreach (var failure in new[] { "Open", "TransactionRead", "PartialStage", "Commit", "Revoke" })
    await Test("transaction failure and rollback: " + failure, async () =>
    {
        var f = new AssignmentFixture(); var one = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0); var before = State(f);
        f.Store.Failure = failure;
        await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1, AssignmentIds.Therapist)), "SAVE_UNAVAILABLE", 503);
        Check(State(f) == before && f.Store.Commits == 1, "entire set/revision/audit unchanged");
        if (failure is "PartialStage" or "Commit" or "Revoke") Check(f.Store.Rollbacks == 1, "staged fake mutation discarded");
        f.Store.Failure = null;
        Check((await f.Service.RevokeAsync(Manager(), AssignmentIds.Case, one.Current[0].AssignmentId, 1)).Revision == 2, "failed transaction releases fake lock");
    });
await Test("authorization/personnel failure and duplicate/mismatched directory rows never grant", async () =>
{
    var f = new AssignmentFixture(); f.Access.Fail = true;
    await Expect(() => f.Service.GetAsync(Manager(), AssignmentIds.Case), "AUTHORIZATION_UNAVAILABLE", 503);
    f.Access.Fail = false; f.Permissions.Fail = true;
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "AUTHORIZATION_UNAVAILABLE", 503);
    f.Permissions.Fail = false; f.Directory.Fail = true;
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "DIRECTORY_UNAVAILABLE", 503);
    foreach (var flag in new[] { "Extra", "Duplicate" })
    {
        var g = new AssignmentFixture(); g.Directory.Extra = flag == "Extra"; g.Directory.Duplicates = flag == "Duplicate";
        await Expect(() => g.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "DIRECTORY_UNAVAILABLE", 503);
        Check(g.Store.Commits == 0, "no corrupt source grant");
    }
});
await Test("permission revocation after Stage rolls back the entire write", async () =>
{
    var f = new AssignmentFixture(); f.Store.AfterStage = () => f.Permissions.Manage = false; var before = State(f);
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "FORBIDDEN", 403);
    Check(State(f) == before && f.Store.Rollbacks == 1, "post-stage permission failure rollback");
});
await Test("personnel deactivation before commit rolls back the entire write", async () =>
{
    var f = new AssignmentFixture(); f.Store.AfterStage = () => f.Directory.People[0] = f.Directory.People[0] with { UserActive = false }; var before = State(f);
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "INVALID_EVALUATOR", 400);
    Check(State(f) == before && f.Store.Rollbacks == 1, "post-stage qualification failure rollback");
});
await Test("authority is rechecked after transaction lock acquisition", async () =>
{
    var f = new AssignmentFixture(); f.Access.BeforeRead = n => { if (n == 2) f.Access.Actors[AssignmentIds.Manager] = f.Access.Actors[AssignmentIds.Manager] with { Role = "MEDICAL_STAFF" }; };
    await Expect(() => f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0), "FORBIDDEN", 403);
    Check(f.Store.Commits == 0, "role changed while waiting cannot write");
});
await Test("only active qualified evaluator has membership; membership is not administrative read", async () =>
{
    var f = new AssignmentFixture(); await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    Check(!await f.Service.HasActiveAssignmentAsync(AssignmentIds.Principal(AssignmentIds.Therapist), AssignmentIds.Case), "unassigned false");
    Check(!await f.Service.HasActiveAssignmentAsync(Manager(), AssignmentIds.Case), "manager is not implicitly evaluator");
    await Expect(() => f.Service.GetAsync(AssignmentIds.Principal(AssignmentIds.Doctor), AssignmentIds.Case), "FORBIDDEN", 403);
    f.Directory.People[0] = f.Directory.People[0] with { QualifiedEvaluator = false };
    Check(!await f.Service.HasActiveAssignmentAsync(AssignmentIds.Principal(AssignmentIds.Doctor), AssignmentIds.Case), "qualification removed false");
    f.Directory.Fail = true;
    await Expect(() => f.Service.HasActiveAssignmentAsync(AssignmentIds.Principal(AssignmentIds.Doctor), AssignmentIds.Case), "DIRECTORY_UNAVAILABLE", 503);
});
await Test("configurable unapproved cardinality, clock regression and Revision exhaustion", async () =>
{
    var f = new AssignmentFixture(new(1, 1));
    await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0)), "ASSIGNMENT_LIMIT", 400);
    await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(0, AssignmentIds.Doctor, AssignmentIds.Therapist)), "ASSIGNMENT_LIMIT", 400);
    await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    f.Clock.Now = f.Clock.Now.AddDays(-1);
    await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1)), "ASSIGNMENT_LIMIT", 400);
    var g = new AssignmentFixture(); await g.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    g.Clock.Now = g.Clock.Now.AddDays(-1);
    await Expect(() => g.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1)), "CLOCK_REGRESSION", 503);
    var snapshot = g.Store.Peek(AssignmentIds.Case); g.Store.Seed(snapshot with { Revision = uint.MaxValue });
    Check((await g.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(uint.MaxValue, AssignmentIds.Doctor))).Revision == uint.MaxValue, "no-op does not overflow");
    await Expect(() => g.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(uint.MaxValue)), "REVISION_EXHAUSTED", 409);
});
await Test("corrupt Store snapshots are not returned or overwritten", async () =>
{
    var f = new AssignmentFixture(); await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    foreach (var corrupt in new Func<AssignmentSnapshot, AssignmentSnapshot>[] { s => s with { CaseId = AssignmentIds.Case2 },
        s => s with { OrganizationId = AssignmentIds.OtherOrg }, s => s with { History = [s.History[0], s.History[0] with { AssignmentId = Guid.NewGuid() }] },
        s => s with { History = [s.History[0] with { RevokedByUserId = AssignmentIds.Manager }] },
        s => s with { History = [s.History[0] with { AssignedAtUtc = DateTime.SpecifyKind(s.History[0].AssignedAtUtc, DateTimeKind.Local) }] } })
    {
        f.Store.CorruptRead = corrupt;
        await Expect(() => f.Service.GetAsync(Manager(), AssignmentIds.Case), "ASSIGNMENT_STATE_INVALID", 503);
        await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1)), "ASSIGNMENT_STATE_INVALID", 503);
    }
});
await Test("read failures and cancellation do not fabricate success", async () =>
{
    var f = new AssignmentFixture(); f.Store.Failure = "Read";
    await Expect(() => f.Service.GetAsync(Manager(), AssignmentIds.Case), "STORE_UNAVAILABLE", 503);
    using var cts = new CancellationTokenSource(); cts.Cancel();
    try { await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0, cts.Token); throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { Check(f.Store.Commits == 0, "cancellation preserved"); }
});
await Test("cancellation during pending commit discards staged data and releases the lock", async () =>
{
    var f = new AssignmentFixture(); var before = State(f);
    f.Store.CommitEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    f.Store.CommitRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously).Task;
    using var cts = new CancellationTokenSource();
    var pending = f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0, cts.Token);
    await f.Store.CommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)); cts.Cancel();
    try { await pending; throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { Check(State(f) == before && f.Store.Commits == 0 && f.Store.Rollbacks == 1, "cancelled staged transaction discarded"); }
    f.Store.CommitRelease = null;
    Check((await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0)).Revision == 1, "lock released after cancellation");
});
await Test("same evaluator can be assigned to independent Cases; returned collections are read-only", async () =>
{
    var f = new AssignmentFixture(); var first = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    var before = State(f); var second = await f.Service.AddAsync(Manager(), AssignmentIds.Case2, AssignmentIds.Doctor, 0);
    Check(State(f) == before && second.Revision == 1 && second.Current[0].AssignmentId != first.Current[0].AssignmentId, "Case isolation");
    try { ((IList<AssignmentItemDto>)first.History).Clear(); throw new Exception("Expected immutable DTO collection"); }
    catch (NotSupportedException) { Check(first.History.Count == 1 && State(f) == before, "caller cannot mutate saved history"); }
});
await Test("retained inactive evaluator is revalidated even for a no-op; removal remains possible", async () =>
{
    var f = new AssignmentFixture(); await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0);
    f.Directory.People[0] = f.Directory.People[0] with { UserActive = false }; var before = State(f);
    await Expect(() => f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1, AssignmentIds.Doctor)), "INVALID_EVALUATOR", 400);
    Check(State(f) == before, "no-op cannot reaffirm an ineligible evaluator");
    Check((await f.Service.ReplaceAsync(Manager(), AssignmentIds.Case, Set(1))).Current.Count == 0, "inactive assignment can be revoked");
});
await Test("direct revoke commit failure preserves active membership and audit history", async () =>
{
    var f = new AssignmentFixture(); var one = await f.Service.AddAsync(Manager(), AssignmentIds.Case, AssignmentIds.Doctor, 0); var before = State(f);
    f.Store.Failure = "Commit";
    await Expect(() => f.Service.RevokeAsync(Manager(), AssignmentIds.Case, one.Current[0].AssignmentId, 1), "SAVE_UNAVAILABLE", 503);
    Check(State(f) == before && f.Store.Rollbacks == 1, "failed revoke rolls back interval/revision/audit together");
    Check(await f.Service.HasActiveAssignmentAsync(AssignmentIds.Principal(AssignmentIds.Doctor), AssignmentIds.Case), "failed revoke never removes effective assignment");
});
await Test("Domain types do not alter EF Model, Snapshot, migrations or production policies", () =>
{
    using var db = new ApplicationDbContextFactory().CreateDbContext([]);
    var model = db.GetService<IDesignTimeModel>().Model;
    var assembly = db.GetService<IMigrationsAssembly>();
    var snapshot = db.GetService<IModelRuntimeInitializer>().Initialize(assembly.ModelSnapshot!.Model, true);
    var ops = db.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot.GetRelationalModel(), model.GetRelationalModel());
    var runtimeTables = model.GetRelationalModel().Tables.Count();
    var snapshotTables = snapshot.GetRelationalModel().Tables.Count();
    Check(runtimeTables == 29 && snapshotTables == 29 && assembly.Migrations.Count == 10,
        $"shared 29-table/10-migration baseline (actual runtime {runtimeTables}, snapshot {snapshotTables}, migrations {assembly.Migrations.Count})");
    Check(ops.Count == 0 && model.GetEntityTypes().All(t => t.ClrType != typeof(AssignmentRecord)),
        $"no pending schema changes or Assignment EF entity (operations: {string.Join(", ", ops.Select(op => op.GetType().Name))})");
    var parts = new Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPartManager();
    parts.ApplicationParts.Add(new Microsoft.AspNetCore.Mvc.ApplicationParts.AssemblyPart(typeof(AssignmentService).Assembly));
    parts.FeatureProviders.Add(new Microsoft.AspNetCore.Mvc.Controllers.ControllerFeatureProvider());
    var controllers = new Microsoft.AspNetCore.Mvc.Controllers.ControllerFeature();
    parts.PopulateFeature(controllers);
    var discovered = controllers.Controllers.Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
    Check(new[] { "CasesController", "QuestionnairesController", "ParentMvpController" }.All(discovered.Contains) &&
        !new[] { "CaseAppointmentsController", "CaseContactRecordsController", "CaseFollowUpTasksController",
            "CaseAssessmentAssignmentsController", "QuestionnaireExcelExportController" }.Any(discovered.Contains),
        "common controllers are active and candidate endpoints are not discovered");
    Check(db.Database.GetDbConnection().State == System.Data.ConnectionState.Closed, "offline connection remains closed");
    var services = new ServiceCollection(); services.AddLogging(); services.AddAuthorization(o => o.AddFirstBatchPermissionPolicies());
    using var provider = services.BuildServiceProvider();
    Check(provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Authorization.AuthorizationOptions>>().Value.GetPolicy("Permission:" + AssignmentPermissions.Manage) is null, "candidate Permission not registered");
    Check(typeof(AssignmentService).Assembly.GetTypes().All(t => t.Name != nameof(MemoryAssignmentStore)), "test Store not compiled into API");
    return Task.CompletedTask;
});
Console.WriteLine($"AssignmentHarness: {scenarios - failures}/{scenarios} scenarios passed; {checks} checks; failures={failures}. Offline simulations only.");
Environment.ExitCode = failures == 0 ? 0 : 1;
