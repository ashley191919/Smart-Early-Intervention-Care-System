using System.Security.Claims;

namespace EarlyInterventionCare.Api.Services.CaseTracking;

public enum CaseTrackingOperation { ReadContactRecords, CreateContactRecord, ReadAppointments, WriteAppointments, ReadFollowUpTasks, WriteFollowUpTasks }

/// <summary>Server-only scope. Never bind this from requests or derive it from a Case's existence.</summary>
public sealed record CaseTrackingAccess(Guid CaseId, Guid ActorUserId, Guid OrganizationId,
    CaseTrackingOperation Operation);

/// <summary>
/// Must verify current ACTIVE User/Organization, medical eligibility, operation-specific Case scope
/// and assignment rules. ReadableCases does NOT establish write authorization. Throw a safe
/// ContactRecordOperationException on denial; invisible and absent Cases must both return 404.
/// A granted scope must match the sole authenticated userId. No production grant adapter exists yet.
/// </summary>
public interface ICaseTrackingAccessAuthorizer
{
    Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct);
    Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct);
    // Existing adapters never inherit an appointment grant from contact access.
    Task<CaseTrackingAccess> AuthorizeAppointmentReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct)
        => throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED", "無法執行此操作。", 403);
    Task<CaseTrackingAccess> AuthorizeAppointmentWriteAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct)
        => throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED", "無法執行此操作。", 403);
    Task<CaseTrackingAccess> AuthorizeFollowUpTaskReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct)
        => throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED", "無法執行此操作。", 403);
    Task<CaseTrackingAccess> AuthorizeFollowUpTaskWriteAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct)
        => throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED", "無法執行此操作。", 403);
}

public sealed class DenyAllCaseTrackingAccessAuthorizer : ICaseTrackingAccessAuthorizer
{
    private static Task<CaseTrackingAccess> Denied(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        throw new ContactRecordOperationException("CASE_ACCESS_NOT_INTEGRATED", "無法執行此操作。", 403);
    }
    public Task<CaseTrackingAccess> AuthorizeReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) => Denied(ct);
    public Task<CaseTrackingAccess> AuthorizeCreateAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) => Denied(ct);
    public Task<CaseTrackingAccess> AuthorizeAppointmentReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) => Denied(ct);
    public Task<CaseTrackingAccess> AuthorizeAppointmentWriteAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) => Denied(ct);
    public Task<CaseTrackingAccess> AuthorizeFollowUpTaskReadAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) => Denied(ct);
    public Task<CaseTrackingAccess> AuthorizeFollowUpTaskWriteAsync(ClaimsPrincipal user, Guid caseId, CancellationToken ct) => Denied(ct);
}
