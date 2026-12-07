using System.Security.Claims;
using EarlyInterventionCare.Api.Services.CaseTracking;

namespace EarlyInterventionCare.Api.Services.Cases;

internal sealed class StaffCaseOperationsAdapter(CaseOperationAuthorizer authorizer)
    : ICaseTrackingAccessAuthorizer, ICaseStatusAccessAuthorizer, ICaseStatusHistoryAccessAuthorizer
{
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) =>
        TrackingAsync(caseId, "case.contact_record.read", CaseTrackingOperation.ReadContactRecords, false, ct);

    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) =>
        TrackingAsync(caseId, "case.contact_record.create", CaseTrackingOperation.CreateContactRecord, true, ct);

    public Task<CaseTrackingAccess> AuthorizeAppointmentReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) =>
        TrackingAsync(caseId, "case.appointment.read", CaseTrackingOperation.ReadAppointments, false, ct);

    public Task<CaseTrackingAccess> AuthorizeAppointmentWriteAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) =>
        TrackingAsync(caseId, "case.appointment.write", CaseTrackingOperation.WriteAppointments, true, ct);

    public Task<CaseTrackingAccess> AuthorizeFollowUpTaskReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) =>
        TrackingAsync(caseId, "case.follow_up_task.read", CaseTrackingOperation.ReadFollowUpTasks, false, ct);

    public Task<CaseTrackingAccess> AuthorizeFollowUpTaskWriteAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) =>
        TrackingAsync(caseId, "case.follow_up_task.write", CaseTrackingOperation.WriteFollowUpTasks, true, ct);

    private async Task<CaseTrackingAccess> TrackingAsync(Guid caseId, string permission, CaseTrackingOperation operation,
        bool write, CancellationToken ct)
    {
        var actor = await authorizer.AuthorizeAsync(caseId, permission,
            write ? CaseRelationship.CaseManagement : CaseRelationship.CaseRead, ct);
        return new(caseId, actor.UserId, actor.OrganizationId, operation);
    }

    public async Task<CaseStatusAccessDecision> AuthorizeChangeAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct)
    {
        var actor = await authorizer.AuthorizeAsync(caseId, "case.status.update", CaseRelationship.CaseManagement, ct);
        return CaseStatusAccessDecision.Granted() with { OrganizationId = actor.OrganizationId };
    }

    async Task<CaseStatusHistoryAccessDecision> ICaseStatusHistoryAccessAuthorizer.AuthorizeReadAsync(
        ClaimsPrincipal user, Guid caseId, CancellationToken ct)
    {
        var actor = await authorizer.AuthorizeAsync(caseId, "case.status_history.read", CaseRelationship.CaseRead, ct);
        return CaseStatusHistoryAccessDecision.Granted(canViewReason: false) with { OrganizationId = actor.OrganizationId };
    }
}
