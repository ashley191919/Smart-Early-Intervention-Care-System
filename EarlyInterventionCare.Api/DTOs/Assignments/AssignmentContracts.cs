using System.Text.Json.Serialization;

namespace EarlyInterventionCare.Api.DTOs.Assignments;

// Assignment HTTP contracts. Audit, actor and organization are server-owned.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReplaceAssignmentsRequest(IReadOnlyList<Guid>? EvaluatorUserIds, uint? ExpectedRevision);

public sealed record AssignmentItemDto(Guid AssignmentId, Guid EvaluatorUserId, Guid AssignedByUserId,
    DateTime AssignedAtUtc, uint AssignedRevision, Guid? RevokedByUserId, DateTime? RevokedAtUtc,
    uint? RevokedRevision);

public sealed record AssignmentSetDto(Guid CaseId, uint Revision, IReadOnlyList<AssignmentItemDto> Current,
    IReadOnlyList<AssignmentItemDto> History);

public sealed record EvaluatorCandidateDto(Guid UserId, string DisplayName, string ProfessionalType, string Specialty);
