using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Cases;

public enum CaseRelationship
{
    CaseManagement,
    ActiveAssessmentAssignment,
    CaseRead
}

/// <summary>Server-side lookup for a current persisted actor-to-case relationship.</summary>
public interface ICaseRelationshipSource
{
    Task<IQueryable<Guid>> ActiveCaseIdsAsync(CaseActor actor, CancellationToken ct);
}

public sealed record MedicalCaseReadScope(CaseActor Actor, IQueryable<CaseRecord> Cases);

/// <summary>
/// Shared foundation for new staff operations. Adapters supply a server-selected Permission and
/// relationship for each operation. Writes must revalidate in their transaction where required.
/// Task/field disclosure checks remain in the calling adapter.
/// </summary>
public sealed class CaseOperationAuthorizer(
    IHttpContextAccessor http,
    CaseAccessService cases,
    IPermissionService permissions,
    ICaseRelationshipSource relationships)
{
    public async Task<CaseActor> AuthorizeAsync(Guid caseId, string permission,
        CaseRelationship relationship, CancellationToken ct = default)
    {
        var actor = await AuthorizeActorAsync(permission, ct);
        var scoped = await ScopedCasesAsync(actor, relationship, ct);
        if (!await scoped.AnyAsync(c => c.CaseId == caseId, ct))
            throw new CaseAccessException("CASE_NOT_FOUND", 404, "找不到個案。");

        return actor;
    }

    public async Task<MedicalCaseReadScope> AuthorizeReadScopeAsync(string permission, CancellationToken ct = default)
    {
        var actor = await AuthorizeActorAsync(permission, ct);
        return new(actor, await ScopedCasesAsync(actor, CaseRelationship.CaseRead, ct));
    }

    internal async Task<CaseActor> AuthorizeActorAsync(string permission, CancellationToken ct)
    {
        var actor = await ResolveActorAsync(ct);
        if (!await permissions.HasPermissionAsync(actor.UserId, permission, ct))
            throw new CaseAccessException("FORBIDDEN", 403, "沒有此操作權限。");
        return actor;
    }

    internal async Task<CaseActor> ResolveActorAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var context = http.HttpContext;
        var authentication = context is null ? null :
            await context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        var identities = authentication is { Succeeded: true, Principal: { } principal }
            ? principal.Identities.Where(identity => identity.IsAuthenticated).ToArray()
            : [];

        var ids = identities.Length == 1 ? identities[0].FindAll("userId").ToArray() : [];
        if (ids.Length != 1 || !Guid.TryParse(ids[0].Value, out var userId) || userId == Guid.Empty)
            throw new CaseAccessException("UNAUTHENTICATED", 401, "請先登入。");

        return await cases.ResolveMedicalActorAsync(userId, ct);
    }

    private async Task<IQueryable<CaseRecord>> ScopedCasesAsync(CaseActor actor, CaseRelationship relationship, CancellationToken ct)
    {
        var tenantCases = cases.TenantCases(actor);
        var manager = actor.Role == StaffSessionAuthorization.CaseManagerRole;
        if (manager && relationship is CaseRelationship.CaseManagement or CaseRelationship.CaseRead)
            return tenantCases;

        if (relationship is not (CaseRelationship.CaseRead or CaseRelationship.ActiveAssessmentAssignment))
            return tenantCases.Where(_ => false);

        var assignedIds = await relationships.ActiveCaseIdsAsync(actor, ct);
        return tenantCases.Where(c => assignedIds.Contains(c.CaseId));
    }
}
