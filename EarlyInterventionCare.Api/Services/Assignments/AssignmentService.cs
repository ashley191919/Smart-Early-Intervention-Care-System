using System.Security.Claims;
using EarlyInterventionCare.Api.DTOs.Assignments;
using EarlyInterventionCare.Api.Services.Authorization;
using EarlyInterventionCare.Api.Services.Cases;

namespace EarlyInterventionCare.Api.Services.Assignments;

/// <summary>Offline core only. No EF, Host registration, authentication scheme or production Case Scope change.</summary>
public sealed class AssignmentService : IAssignmentService
{
    private readonly IAssignmentStore store;
    private readonly IAssignmentAccessAuthorizer access;
    private readonly IAssignmentPersonnelDirectory personnel;
    private readonly IPermissionService permissions;
    private readonly TimeProvider clock;
    private readonly AssignmentRules rules;
    public AssignmentService(IAssignmentStore store, IAssignmentAccessAuthorizer access,
        IAssignmentPersonnelDirectory personnel, IPermissionService permissions, TimeProvider clock,
        AssignmentRules? rules = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.access = access ?? throw new ArgumentNullException(nameof(access));
        this.personnel = personnel ?? throw new ArgumentNullException(nameof(personnel));
        this.permissions = permissions ?? throw new ArgumentNullException(nameof(permissions));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.rules = rules ?? new();
        if (this.rules.MinimumActive < 0 || this.rules.MaximumActive < this.rules.MinimumActive)
            throw new ArgumentException("Invalid candidate assignment limits.", nameof(rules));
    }
    private static AssignmentOperationException Error(string code, int status) => new(code, status switch
    {
        400 => "請確認分配資料。", 401 => "請重新登入。", 403 => "無法執行此操作。",
        404 => "找不到可存取的個案或分配。", 409 => "分配資料已變更，請重新查詢。", _ => "評估人員分配服務暫時無法使用。"
    }, status);
    private static Guid UserId(ClaimsPrincipal principal)
    {
        var identities = principal?.Identities.Where(i => i.IsAuthenticated).ToArray();
        if (identities?.Length != 1) throw Error("UNAUTHENTICATED", 401);
        var ids = identities[0].FindAll("userId").ToArray();
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var id) || id == Guid.Empty) throw Error("UNAUTHENTICATED", 401);
        return id;
    }
    private async Task<AssignmentAccessContext> Context(ClaimsPrincipal principal, Guid caseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var id = UserId(principal);
        if (caseId == Guid.Empty) throw Error("INVALID_INPUT", 400);
        AssignmentAccessContext? context;
        try { context = await access.GetContextAsync(principal, caseId, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (CaseAccessException e) { throw Error(e.Code, e.Status); }
        catch { throw Error("AUTHORIZATION_UNAVAILABLE", 503); }
        if (context is null || context.Actor is null || !context.Actor.UserActive || !context.Actor.OrganizationActive)
            throw Error("UNAUTHENTICATED", 401);
        if (context.Actor.UserId != id || context.Actor.OrganizationId == Guid.Empty || context.CaseId != caseId)
            throw Error("AUTHORIZATION_UNAVAILABLE", 503);
        return context;
    }
    private async Task<AssignmentScope> Authorize(ClaimsPrincipal principal, Guid caseId, bool write, CancellationToken ct)
    {
        var context = await Context(principal, caseId, ct); var actor = context.Actor;
        if (actor.Role != "CASE_MANAGER" || write && !actor.ManagerQualified) throw Error("FORBIDDEN", 403);
        bool allowed;
        try { allowed = await permissions.HasPermissionAsync(actor.UserId, write ? AssignmentPermissions.Manage : AssignmentPermissions.Read, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Error("AUTHORIZATION_UNAVAILABLE", 503); }
        if (!allowed) throw Error("FORBIDDEN", 403);
        if (context.CaseOrganizationId != actor.OrganizationId) throw Error("CASE_NOT_FOUND", 404);
        return new(caseId, actor.OrganizationId, actor.UserId);
    }
    internal static bool Eligible(AssignmentPersonnel person, Guid org) => person is not null && person.UserId != Guid.Empty &&
        person.OrganizationId == org && person.Role == "MEDICAL_STAFF" && person.UserActive && person.OrganizationActive &&
        person.QualifiedEvaluator && !string.IsNullOrWhiteSpace(person.DisplayName) &&
        !string.IsNullOrWhiteSpace(person.ProfessionalType) && !string.IsNullOrWhiteSpace(person.Specialty);
    private async Task<IReadOnlyList<AssignmentPersonnel>> Directory(Func<Task<IReadOnlyList<AssignmentPersonnel>>> read, CancellationToken ct)
    {
        try
        {
            var rows = await read();
            if (rows is null || rows.Any(p => p is null) || rows.Select(p => p.UserId).Distinct().Count() != rows.Count)
                throw new InvalidOperationException();
            return rows;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Error("DIRECTORY_UNAVAILABLE", 503); }
    }
    private static void Validate(AssignmentScope scope, AssignmentSnapshot? snapshot)
    {
        if (snapshot is null || snapshot.CaseId != scope.CaseId || snapshot.OrganizationId != scope.OrganizationId || snapshot.History is null)
            throw Error("ASSIGNMENT_STATE_INVALID", 503);
        var ids = new HashSet<Guid>(); var active = new HashSet<Guid>();
        foreach (var row in snapshot.History)
        {
            if (row is null || row.AssignmentId == Guid.Empty || !ids.Add(row.AssignmentId) || row.CaseId != scope.CaseId ||
                row.OrganizationId != scope.OrganizationId || row.EvaluatorUserId == Guid.Empty || row.AssignedByUserId == Guid.Empty ||
                row.AssignedRevision == 0 || row.AssignedRevision > snapshot.Revision || row.AssignedAtUtc.Kind != DateTimeKind.Utc ||
                row.AssignedAtUtc.Year < 1000 || row.IsActive && !active.Add(row.EvaluatorUserId)) throw Error("ASSIGNMENT_STATE_INVALID", 503);
            if (row.IsActive ? row.RevokedByUserId is not null || row.RevokedRevision is not null :
                row.RevokedByUserId is null || row.RevokedByUserId == Guid.Empty || row.RevokedRevision is null ||
                row.RevokedRevision <= row.AssignedRevision || row.RevokedRevision > snapshot.Revision ||
                row.RevokedAtUtc!.Value.Kind != DateTimeKind.Utc || row.RevokedAtUtc < row.AssignedAtUtc)
                throw Error("ASSIGNMENT_STATE_INVALID", 503);
        }
        if (snapshot.Revision == 0 && snapshot.History.Count != 0 || snapshot.Revision > 0 && snapshot.History.Count == 0)
            throw Error("ASSIGNMENT_STATE_INVALID", 503);
    }
    private async Task ValidatePeople(HashSet<Guid> ids, Guid organizationId, CancellationToken ct)
    {
        var people = await Directory(() => personnel.FindAsync(ids.Order().ToArray(), ct), ct);
        if (people.Any(p => !ids.Contains(p.UserId))) throw Error("DIRECTORY_UNAVAILABLE", 503);
        if (people.Count != ids.Count || people.Any(p => !Eligible(p, organizationId))) throw Error("INVALID_EVALUATOR", 400);
    }
    private static AssignmentSetDto Dto(AssignmentSnapshot snapshot)
    {
        var history = snapshot.History.OrderBy(r => r.AssignedRevision).ThenBy(r => r.AssignmentId)
            .Select(r => new AssignmentItemDto(r.AssignmentId, r.EvaluatorUserId, r.AssignedByUserId, r.AssignedAtUtc,
                r.AssignedRevision, r.RevokedByUserId, r.RevokedAtUtc, r.RevokedRevision)).ToArray();
        return new(snapshot.CaseId, snapshot.Revision, Array.AsReadOnly(history.Where(r => r.RevokedAtUtc is null).ToArray()), Array.AsReadOnly(history));
    }
    public async Task<AssignmentSetDto> GetAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct = default)
    {
        var scope = await Authorize(principal, caseId, false, ct);
        AssignmentSnapshot? snapshot;
        try { snapshot = await store.ReadAsync(scope, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Error("STORE_UNAVAILABLE", 503); }
        if (snapshot is null) throw Error("CASE_NOT_FOUND", 404);
        Validate(scope, snapshot); return Dto(snapshot);
    }
    public async Task<IReadOnlyList<EvaluatorCandidateDto>> CandidatesAsync(ClaimsPrincipal principal, Guid caseId,
        string? search = null, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        var scope = await Authorize(principal, caseId, false, ct);
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100) throw Error("INVALID_INPUT", 400);
        var term = search?.Trim() ?? "";
        var rows = await Directory(() => personnel.ListAsync(scope.OrganizationId, ct), ct);
        return rows.Where(p => Eligible(p, scope.OrganizationId) && (p.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            p.Specialty.Contains(term, StringComparison.OrdinalIgnoreCase) || p.ProfessionalType.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.DisplayName, StringComparer.Ordinal).ThenBy(p => p.UserId).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new EvaluatorCandidateDto(p.UserId, p.DisplayName, p.ProfessionalType, p.Specialty)).ToArray();
    }
    public Task<AssignmentSetDto> ReplaceAsync(ClaimsPrincipal principal, Guid caseId, ReplaceAssignmentsRequest? request, CancellationToken ct = default)
    {
        if (request?.EvaluatorUserIds is null || request.ExpectedRevision is null) throw Error("INVALID_INPUT", 400);
        var ids = request.EvaluatorUserIds.ToArray();
        if (ids.Any(id => id == Guid.Empty)) throw Error("INVALID_INPUT", 400);
        if (ids.Distinct().Count() != ids.Length) throw Error("DUPLICATE_EVALUATOR", 400);
        return Mutate(principal, caseId, request.ExpectedRevision.Value, _ => ids.ToHashSet(), ct);
    }
    public Task<AssignmentSetDto> AddAsync(ClaimsPrincipal principal, Guid caseId, Guid evaluatorUserId, uint expectedRevision, CancellationToken ct = default)
    {
        if (evaluatorUserId == Guid.Empty) throw Error("INVALID_INPUT", 400);
        return Mutate(principal, caseId, expectedRevision, snapshot =>
        {
            var ids = snapshot.History.Where(r => r.IsActive).Select(r => r.EvaluatorUserId).ToHashSet();
            if (!ids.Add(evaluatorUserId)) throw Error("ALREADY_ASSIGNED", 409); return ids;
        }, ct);
    }
    public Task<AssignmentSetDto> RevokeAsync(ClaimsPrincipal principal, Guid caseId, Guid assignmentId, uint expectedRevision, CancellationToken ct = default)
    {
        if (assignmentId == Guid.Empty) throw Error("INVALID_INPUT", 400);
        return Mutate(principal, caseId, expectedRevision, snapshot =>
        {
            var row = snapshot.History.SingleOrDefault(r => r.AssignmentId == assignmentId) ?? throw Error("ASSIGNMENT_NOT_FOUND", 404);
            if (!row.IsActive) throw Error("ASSIGNMENT_NOT_ACTIVE", 409);
            return snapshot.History.Where(r => r.IsActive && r.AssignmentId != assignmentId).Select(r => r.EvaluatorUserId).ToHashSet();
        }, ct);
    }
    private async Task<AssignmentSetDto> Mutate(ClaimsPrincipal principal, Guid caseId, uint expected,
        Func<AssignmentSnapshot, HashSet<Guid>> select, CancellationToken ct)
    {
        var scope = await Authorize(principal, caseId, true, ct);
        try
        {
            await using var tx = await store.OpenAsync(scope, ct) ?? throw Error("CASE_NOT_FOUND", 404);
            if (await Authorize(principal, caseId, true, ct) != scope) throw Error("FORBIDDEN", 403);
            var snapshot = await tx.ReadAsync(ct); Validate(scope, snapshot);
            if (snapshot.Revision != expected) throw Error("REVISION_CONFLICT", 409);
            var ids = select(snapshot);
            if (ids.Count < rules.MinimumActive || ids.Count > rules.MaximumActive) throw Error("ASSIGNMENT_LIMIT", 400);
            await ValidatePeople(ids, scope.OrganizationId, ct);
            if (await Authorize(principal, caseId, true, ct) != scope) throw Error("FORBIDDEN", 403);
            var previous = snapshot.History.Where(r => r.IsActive).Select(r => r.EvaluatorUserId).ToHashSet();
            if (previous.SetEquals(ids)) return Dto(snapshot); // No revision/history/write on a verified no-op.
            if (snapshot.Revision == uint.MaxValue) throw Error("REVISION_EXHAUSTED", 409);
            var now = clock.GetUtcNow().UtcDateTime; now = now.AddTicks(-(now.Ticks % 10));
            if (now.Year < 1000 || snapshot.History.Any(r => r.AssignedAtUtc > now || r.RevokedAtUtc > now)) throw Error("CLOCK_REGRESSION", 503);
            var revision = snapshot.Revision + 1;
            var history = snapshot.History.Select(r => r.IsActive && !ids.Contains(r.EvaluatorUserId)
                ? r with { RevokedByUserId = scope.ActorUserId, RevokedAtUtc = now, RevokedRevision = revision } : r).ToList();
            foreach (var id in ids.Except(previous).Order()) history.Add(new(Guid.NewGuid(), caseId, scope.OrganizationId,
                id, scope.ActorUserId, now, revision));
            var updated = new AssignmentSnapshot(caseId, scope.OrganizationId, revision, history.ToArray());
            Validate(scope, updated); var result = Dto(updated);
            await tx.StageAsync(updated, ct);
            if (await Authorize(principal, caseId, true, ct) != scope) throw Error("FORBIDDEN", 403);
            await ValidatePeople(ids, scope.OrganizationId, ct);
            await tx.CommitAsync(ct); return result;
        }
        catch (AssignmentOperationException) { throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Error("SAVE_UNAVAILABLE", 503); }
    }
    public async Task<bool> HasActiveAssignmentAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct = default)
    {
        var context = await Context(principal, caseId, ct); var actor = context.Actor;
        if (actor.Role != "MEDICAL_STAFF") return false;
        if (context.CaseOrganizationId != actor.OrganizationId) throw Error("CASE_NOT_FOUND", 404);
        var scope = new AssignmentScope(caseId, actor.OrganizationId, actor.UserId);
        AssignmentSnapshot? snapshot;
        try { snapshot = await store.ReadAsync(scope, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw Error("STORE_UNAVAILABLE", 503); }
        if (snapshot is null) throw Error("CASE_NOT_FOUND", 404); Validate(scope, snapshot);
        if (!snapshot.History.Any(r => r.IsActive && r.EvaluatorUserId == actor.UserId)) return false;
        var matches = await Directory(() => personnel.FindAsync([actor.UserId], ct), ct);
        return matches.Count == 1 && matches[0].UserId == actor.UserId && Eligible(matches[0], actor.OrganizationId);
    }
}
