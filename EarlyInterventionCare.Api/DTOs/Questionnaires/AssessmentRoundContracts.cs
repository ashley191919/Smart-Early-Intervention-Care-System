using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace EarlyInterventionCare.Api.DTOs.Questionnaires;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentRoundChange([Required] uint? ExpectedRevision);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CancelQuestionnaireTaskRequest([Required, StringLength(500)] string? Reason);

public sealed record CurrentAssessmentRoundDto(uint? AssignmentRound, DateTime? AssignmentsConfirmedAtUtc,
    uint Revision, string CaseStatus, int RequiredTaskCount, int RequiredSubmittedCount, bool AllRequiredSubmitted);

public sealed record CancelQuestionnaireTaskResponse(Guid CaseId, Guid TaskId, string TaskStatus,
    string CancellationReason, Guid CancelledByUserId, DateTime CancelledAtUtc, CurrentAssessmentRoundDto CurrentRound);
