using EarlyInterventionCare.Api.Data;
using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Services.Authentication;
using EarlyInterventionCare.Api.Services.Cases;
using Microsoft.EntityFrameworkCore;

namespace EarlyInterventionCare.Api.Services.Assignments;

public sealed class EfAssessmentCaseRelationshipSource(ApplicationDbContext db, IAssignmentPersonnelDirectory personnel)
    : ICaseRelationshipSource
{
    public async Task<IQueryable<Guid>> ActiveCaseIdsAsync(CaseActor actor, CancellationToken ct)
    {
        var intervals = db.Set<AssessmentAssignmentInterval>().AsNoTracking();
        if (actor.Role != StaffSessionAuthorization.MedicalStaffRole)
            return intervals.Where(_ => false).Select(i => i.CaseId);

        var matches = await personnel.FindAsync([actor.UserId], ct);
        if (matches.Count != 1 || matches[0].UserId != actor.UserId ||
            !AssignmentService.Eligible(matches[0], actor.OrganizationId))
            return intervals.Where(_ => false).Select(i => i.CaseId);

        return from interval in intervals
               join set in db.Set<AssessmentAssignmentSet>() on interval.CaseId equals set.CaseId
               where interval.EvaluatorUserId == actor.UserId && interval.RevokedRevision == null &&
                   set.OrganizationId == actor.OrganizationId
               select interval.CaseId;
    }
}
