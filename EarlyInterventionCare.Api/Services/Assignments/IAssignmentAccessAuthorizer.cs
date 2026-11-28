using System.Security.Claims;

namespace EarlyInterventionCare.Api.Services.Assignments;

/// <summary>
/// Trusted server adapter boundary; no production implementation or registration in this phase.
/// Future adapter should reuse CaseAccessService's current DB identity/organization checks.
/// Read fresh account/Case ownership and qualifications, including inside the active write transaction.
/// Null means no current actor. CaseOrganizationId=null conceals absent/unowned Cases.
/// Never construct this context from JSON, role/organization claims, or Case existence alone.
/// </summary>
public interface IAssignmentAccessAuthorizer
{
    Task<AssignmentAccessContext?> GetContextAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct);
}

public interface IAssignmentPersonnelDirectory
{
    // Independent trusted directory snapshot; Service filters eligibility/scope before sorting and pagination.
    Task<IReadOnlyList<AssignmentPersonnel>> ListAsync(Guid organizationId, CancellationToken ct);
    // During writes, use fresh/locked values enlisted in the Store transaction, not a stale personnel cache.
    Task<IReadOnlyList<AssignmentPersonnel>> FindAsync(IReadOnlyList<Guid> userIds, CancellationToken ct);
}
