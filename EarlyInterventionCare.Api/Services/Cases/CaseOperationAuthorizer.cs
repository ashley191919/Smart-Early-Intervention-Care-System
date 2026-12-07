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
    Task<bool> HasRelationshipAsync(CaseActor actor, Guid caseId, CaseRelationship relationship, CancellationToken ct);
}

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
        var actor = await ResolveActorAsync(ct);
        if (!await permissions.HasPermissionAsync(actor.UserId, permission, ct))
            throw new CaseAccessException("FORBIDDEN", 403, "沒有此操作權限。");

        if (!Enum.IsDefined(relationship) ||
            !await cases.ReadableCases(actor).AnyAsync(c => c.CaseId == caseId, ct) ||
            !await HasRelationshipAsync(actor, caseId, relationship, ct))
            throw new CaseAccessException("CASE_NOT_FOUND", 404, "找不到個案。");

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

    private Task<bool> HasRelationshipAsync(CaseActor actor, Guid caseId, CaseRelationship relationship, CancellationToken ct)
    {
        var manager = actor.Role == StaffSessionAuthorization.CaseManagerRole;
        if (relationship == CaseRelationship.CaseManagement || relationship == CaseRelationship.CaseRead && manager)
            return Task.FromResult(manager);

        return relationships.HasRelationshipAsync(actor, caseId, CaseRelationship.ActiveAssessmentAssignment, ct);
    }
}
