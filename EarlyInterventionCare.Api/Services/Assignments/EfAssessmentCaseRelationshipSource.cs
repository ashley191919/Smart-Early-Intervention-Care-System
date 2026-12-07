using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Assignments;

public sealed class EfAssessmentCaseRelationshipSource(ApplicationDbContext db, IAssignmentPersonnelDirectory personnel)
    : ICaseRelationshipSource
{
    public async Task<bool> HasRelationshipAsync(CaseActor actor, Guid caseId, CaseRelationship relationship, CancellationToken ct)
    {
        if (relationship != CaseRelationship.ActiveAssessmentAssignment ||
            actor.Role != StaffSessionAuthorization.MedicalStaffRole)
            return false;

        var active = await (
            from interval in db.Set<AssessmentAssignmentInterval>()
            join set in db.Set<AssessmentAssignmentSet>() on interval.CaseId equals set.CaseId
            join record in db.Cases on set.CaseId equals record.CaseId
            where interval.CaseId == caseId && interval.EvaluatorUserId == actor.UserId &&
                interval.RevokedRevision == null && set.OrganizationId == actor.OrganizationId &&
                record.OrganizationId == actor.OrganizationId
            select interval.AssignmentId).AnyAsync(ct);
        if (!active)
            return false;

        var matches = await personnel.FindAsync([actor.UserId], ct);
        return matches.Count == 1 && matches[0].UserId == actor.UserId &&
            AssignmentService.Eligible(matches[0], actor.OrganizationId);
    }
}

// The shared identity tables have no trusted professional qualification fields.
// Keep clinical eligibility closed until a verified personnel source is configured.
internal sealed class UnconfiguredAssignmentPersonnelDirectory : IAssignmentPersonnelDirectory
{
    public Task<IReadOnlyList<AssignmentPersonnel>> ListAsync(Guid organizationId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<AssignmentPersonnel>>([]);
    }

    public Task<IReadOnlyList<AssignmentPersonnel>> FindAsync(IReadOnlyList<Guid> userIds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<AssignmentPersonnel>>([]);
    }
}
