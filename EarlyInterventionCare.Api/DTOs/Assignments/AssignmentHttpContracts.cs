using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace EarlyInterventionCare.Api.DTOs.Assignments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AddAssignmentRequest([Required] Guid? EvaluatorUserId,
    [Required] uint? ExpectedRevision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RevokeAssignmentRequest([Required] uint? ExpectedRevision);

public sealed record AssignmentHistoryDto(Guid CaseId, uint Revision, IReadOnlyList<AssignmentItemDto> History);
