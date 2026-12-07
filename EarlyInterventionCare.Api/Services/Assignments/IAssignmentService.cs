using System.Security.Claims;
using EarlyInterventionCare.Api.DTOs.Assignments;

namespace EarlyInterventionCare.Api.Services.Assignments;

public interface IAssignmentService
{
    Task<AssignmentSetDto> GetAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct = default);
    Task<IReadOnlyList<EvaluatorCandidateDto>> CandidatesAsync(ClaimsPrincipal principal, Guid caseId,
        string? search = null, int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<AssignmentSetDto> ReplaceAsync(ClaimsPrincipal principal, Guid caseId,
        ReplaceAssignmentsRequest? request, CancellationToken ct = default);
    Task<AssignmentSetDto> AddAsync(ClaimsPrincipal principal, Guid caseId, Guid evaluatorUserId,
        uint expectedRevision, CancellationToken ct = default);
    Task<AssignmentSetDto> RevokeAsync(ClaimsPrincipal principal, Guid caseId, Guid assignmentId,
        uint expectedRevision, CancellationToken ct = default);
    // Membership/eligibility predicate only: never a replacement for an operation Permission or formal Case Scope.
    Task<bool> HasActiveAssignmentAsync(ClaimsPrincipal principal, Guid caseId, CancellationToken ct = default);
}
