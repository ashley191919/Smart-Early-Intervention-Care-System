using System.Collections.Concurrent;
using System.Security.Claims;
using EarlyInterventionCare.Api.Services.Assignments;
using EarlyInterventionCare.Api.Services.Authorization;

// All implementations in this file are test-only. Never referenced or registered by the API Host.
static class AssignmentIds
{
    public static readonly Guid Org = Guid.Parse("10000000-0000-4000-8000-000000000001");
    public static readonly Guid OtherOrg = Guid.Parse("10000000-0000-4000-8000-000000000002");
    public static readonly Guid Manager = Guid.Parse("20000000-0000-4000-8000-000000000001");
    public static readonly Guid Manager2 = Guid.Parse("20000000-0000-4000-8000-000000000002");
    public static readonly Guid Doctor = Guid.Parse("30000000-0000-4000-8000-000000000001");
    public static readonly Guid Therapist = Guid.Parse("30000000-0000-4000-8000-000000000002");
    public static readonly Guid Foreign = Guid.Parse("30000000-0000-4000-8000-000000000003");
    public static readonly Guid Inactive = Guid.Parse("30000000-0000-4000-8000-000000000004");
    public static readonly Guid Unqualified = Guid.Parse("30000000-0000-4000-8000-000000000005");
    public static readonly Guid Case = Guid.Parse("40000000-0000-4000-8000-000000000001");
    public static readonly Guid Case2 = Guid.Parse("40000000-0000-4000-8000-000000000002");
    public static readonly Guid ForeignCase = Guid.Parse("40000000-0000-4000-8000-000000000003");
    public static ClaimsPrincipal Principal(Guid? id = null, string roleClaim = "CASE_MANAGER") => new(new ClaimsIdentity(
        [new Claim("userId", (id ?? Manager).ToString()), new Claim("role", roleClaim), new Claim("organizationId", OtherOrg.ToString())], "offline-assignment"));
}

sealed class AssignmentTestClock : TimeProvider
{
    public DateTimeOffset Now = new(2026, 11, 28, 12, 34, 56, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now.AddTicks(1234567);
}

sealed class AssignmentTestAccess : IAssignmentAccessAuthorizer
{
    public readonly Dictionary<Guid, AssignmentActor> Actors = new()
    {
        [AssignmentIds.Manager] = new(AssignmentIds.Manager, AssignmentIds.Org, "CASE_MANAGER", true, true, true),
        [AssignmentIds.Manager2] = new(AssignmentIds.Manager2, AssignmentIds.Org, "CASE_MANAGER", true, true, true),
        [AssignmentIds.Doctor] = new(AssignmentIds.Doctor, AssignmentIds.Org, "MEDICAL_STAFF", true, true, false),
        [AssignmentIds.Therapist] = new(AssignmentIds.Therapist, AssignmentIds.Org, "MEDICAL_STAFF", true, true, false),
        [AssignmentIds.Foreign] = new(AssignmentIds.Foreign, AssignmentIds.OtherOrg, "MEDICAL_STAFF", true, true, false)
    };
    public readonly Dictionary<Guid, Guid> Cases = new() { [AssignmentIds.Case] = AssignmentIds.Org, [AssignmentIds.Case2] = AssignmentIds.Org, [AssignmentIds.ForeignCase] = AssignmentIds.OtherOrg };
    public bool Fail;
    public int Reads;
    public Action<int>? BeforeRead;
    public Func<AssignmentAccessContext, AssignmentAccessContext>? Corrupt;
    public Task<AssignmentAccessContext?> GetContextAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var count = Interlocked.Increment(ref Reads); BeforeRead?.Invoke(count);
        if (Fail) throw new InvalidOperationException("synthetic auth failure");
        var id = Guid.Parse(principal.FindFirst("userId")!.Value);
        if (!Actors.TryGetValue(id, out var actor)) return Task.FromResult<AssignmentAccessContext?>(null);
        var context = new AssignmentAccessContext(actor, caseId, Cases.TryGetValue(caseId, out var org) ? org : null);
        return Task.FromResult<AssignmentAccessContext?>(Corrupt?.Invoke(context) ?? context);
    }
}

sealed class AssignmentTestDirectory : IAssignmentPersonnelDirectory
{
    public readonly List<AssignmentPersonnel> People =
    [
        new(AssignmentIds.Doctor, AssignmentIds.Org, "MEDICAL_STAFF", true, true, true, "王測試醫師", "DOCTOR", "醫師"),
        new(AssignmentIds.Therapist, AssignmentIds.Org, "MEDICAL_STAFF", true, true, true, "林測試治療師", "THERAPIST", "語言治療師"),
        new(AssignmentIds.Foreign, AssignmentIds.OtherOrg, "MEDICAL_STAFF", true, true, true, "外院測試醫師", "DOCTOR", "醫師"),
        new(AssignmentIds.Inactive, AssignmentIds.Org, "MEDICAL_STAFF", false, true, true, "停用測試醫師", "DOCTOR", "醫師"),
        new(AssignmentIds.Unqualified, AssignmentIds.Org, "MEDICAL_STAFF", true, true, false, "未核准測試醫師", "DOCTOR", "醫師")
    ];
    public bool Fail, Extra, Duplicates;
    public int Finds;
    public Task<IReadOnlyList<AssignmentPersonnel>> ListAsync(Guid organizationId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); if (Fail) throw new Exception("synthetic directory failure");
        return Task.FromResult<IReadOnlyList<AssignmentPersonnel>>(People.ToArray()); // Deliberately includes out-of-scope records.
    }
    public Task<IReadOnlyList<AssignmentPersonnel>> FindAsync(IReadOnlyList<Guid> userIds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); Interlocked.Increment(ref Finds);
        if (Fail) throw new Exception("synthetic directory failure");
        var rows = People.Where(p => userIds.Contains(p.UserId)).ToList();
        if (Extra) rows.Add(People.Single(p => p.UserId == AssignmentIds.Foreign));
        if (Duplicates && rows.Count > 0) rows.Add(rows[0]);
        return Task.FromResult<IReadOnlyList<AssignmentPersonnel>>(rows);
    }
}

sealed class AssignmentTestPermissions : IPermissionService
{
    public bool Read = true, Manage = true, Fail;
    public Task<IReadOnlyList<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<string>>([AssignmentPermissions.Read, AssignmentPermissions.Manage]);
    public Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); if (Fail) throw new PermissionLookupException();
        return Task.FromResult(permission == AssignmentPermissions.Read ? Read : permission == AssignmentPermissions.Manage && Manage);
    }
}

sealed class MemoryAssignmentStore : IAssignmentStore
{
    private readonly ConcurrentDictionary<Guid, AssignmentSnapshot> cases = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> gates = new();
    public string? Failure;
    public int Commits, Stages, Opens, Rollbacks;
    public Func<AssignmentSnapshot, AssignmentSnapshot>? CorruptRead;
    public Action? AfterStage;
    public TaskCompletionSource<bool>? CommitEntered;
    public Task? CommitRelease;
    public MemoryAssignmentStore()
    {
        Seed(new(AssignmentIds.Case, AssignmentIds.Org, 0, [])); Seed(new(AssignmentIds.Case2, AssignmentIds.Org, 0, []));
        Seed(new(AssignmentIds.ForeignCase, AssignmentIds.OtherOrg, 0, []));
    }
    private static AssignmentSnapshot Copy(AssignmentSnapshot value) => value with { History = value.History.ToArray() };
    public void Seed(AssignmentSnapshot value) => cases[value.CaseId] = Copy(value);
    public AssignmentSnapshot Peek(Guid id) => Copy(cases[id]);
    public async Task<AssignmentSnapshot?> ReadAsync(AssignmentScope scope, CancellationToken ct)
    {
        if (Failure == "Read") throw new Exception("synthetic read failure");
        var gate = gates.GetOrAdd(scope.CaseId, _ => new(1)); await gate.WaitAsync(ct);
        try { return cases.TryGetValue(scope.CaseId, out var state) && state.OrganizationId == scope.OrganizationId ? CorruptRead?.Invoke(Copy(state)) ?? Copy(state) : null; }
        finally { gate.Release(); }
    }
    public async Task<IAssignmentTransaction?> OpenAsync(AssignmentScope scope, CancellationToken ct)
    {
        if (Failure == "Open") throw new Exception("synthetic open failure");
        var gate = gates.GetOrAdd(scope.CaseId, _ => new(1)); await gate.WaitAsync(ct);
        if (!cases.TryGetValue(scope.CaseId, out var state) || state.OrganizationId != scope.OrganizationId) { gate.Release(); return null; }
        Interlocked.Increment(ref Opens); return new Transaction(this, gate, Copy(state));
    }
    private sealed class Transaction(MemoryAssignmentStore owner, SemaphoreSlim gate, AssignmentSnapshot original) : IAssignmentTransaction
    {
        private AssignmentSnapshot? staged;
        private bool committed, disposed;
        private void Check(CancellationToken ct) { ct.ThrowIfCancellationRequested(); if (disposed || committed) throw new InvalidOperationException(); }
        public Task<AssignmentSnapshot> ReadAsync(CancellationToken ct)
        {
            Check(ct); if (owner.Failure == "TransactionRead") throw new Exception("synthetic read failure");
            return Task.FromResult(owner.CorruptRead?.Invoke(Copy(original)) ?? Copy(original));
        }
        public Task StageAsync(AssignmentSnapshot snapshot, CancellationToken ct)
        {
            Check(ct); Interlocked.Increment(ref owner.Stages);
            if (snapshot.CaseId != original.CaseId || snapshot.OrganizationId != original.OrganizationId) throw new Exception("wrong transaction scope");
            var rows = new List<AssignmentRecord>();
            foreach (var row in snapshot.History)
            {
                rows.Add(row); staged = snapshot with { History = rows.ToArray() };
                if (owner.Failure == "PartialStage" || owner.Failure == "Revoke" && row.RevokedRevision == snapshot.Revision)
                    throw new Exception("synthetic failure after a local mutation");
            }
            staged = Copy(snapshot); owner.AfterStage?.Invoke(); return Task.CompletedTask;
        }
        public async Task CommitAsync(CancellationToken ct)
        {
            Check(ct);
            owner.CommitEntered?.TrySetResult(true);
            if (owner.CommitRelease is not null) await owner.CommitRelease.WaitAsync(ct);
            if (staged is null || owner.Failure == "Commit") throw new Exception("synthetic pre-commit failure");
            owner.cases[original.CaseId] = Copy(staged); committed = true; Interlocked.Increment(ref owner.Commits);
        }
        public ValueTask DisposeAsync()
        {
            if (!disposed) { disposed = true; if (!committed && staged is not null) Interlocked.Increment(ref owner.Rollbacks); gate.Release(); }
            return ValueTask.CompletedTask;
        }
    }
}

sealed class AssignmentFixture
{
    public readonly MemoryAssignmentStore Store = new();
    public readonly AssignmentTestAccess Access = new();
    public readonly AssignmentTestDirectory Directory = new();
    public readonly AssignmentTestPermissions Permissions = new();
    public readonly AssignmentTestClock Clock = new();
    public AssignmentService Service { get; }
    public AssignmentFixture(AssignmentRules? rules = null) => Service = new(Store, Access, Directory, Permissions, Clock, rules);
}
