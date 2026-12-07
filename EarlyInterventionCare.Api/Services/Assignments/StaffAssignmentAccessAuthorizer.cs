using System.Security.Claims;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Assignments;

internal sealed class StaffAssignmentAccessAuthorizer(CaseOperationAuthorizer authorizer, CaseAccessService cases)
    : IAssignmentAccessAuthorizer
{
    public async Task<AssignmentAccessContext?> GetContextAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct)
    {
        var actor = await authorizer.ResolveActorAsync(ct);
        var visible = await cases.ReadableCases(actor).AnyAsync(c => c.CaseId == caseId, ct);
        // AssignmentService verifies the HTTP principal matches this actor, restricts
        // management to CASE_MANAGER and checks the specific permission on each use.
        return new(new(actor.UserId, actor.OrganizationId, actor.Role, true, true,
            actor.Role == StaffSessionAuthorization.CaseManagerRole), caseId, visible ? actor.OrganizationId : null);
    }
}
