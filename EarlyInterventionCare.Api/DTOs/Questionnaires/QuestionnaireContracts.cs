using System.ComponentModel.DataAnnotations;

namespace EarlyInterventionCare.Api.DTOs.Questionnaires;

public sealed record CaseTasksCompletionResponse(Guid CaseId, int TotalTaskCount,
    int RequiredTaskCount, int RequiredSubmittedCount, int RequiredPendingCount,
    int RequiredInProgressCount, bool AllRequiredSubmitted)
{
    public CurrentAssessmentRoundDto? CurrentRound { get; init; }
}

public sealed class AssignQuestionnaireRequest
{
    [Required] public Guid? QuestionnaireVersionId { get; init; }
    [Required, RegularExpression("^(PARENT|TEACHER)$")]
    public string RespondentRole { get; init; } = string.Empty;
    [Required, Range(1, int.MaxValue)] public int? AssignmentRound { get; init; }
    [Required] public bool? IsRequired { get; init; }
}

public sealed record AssignQuestionnaireBatchRequest(
    [Required, MinLength(1), MaxLength(50)] IReadOnlyList<AssignQuestionnaireRequest> Items);

public sealed record AssignedQuestionnaire(Guid TaskId, Guid QuestionnaireVersionId,
    string RespondentRole, uint AssignmentRound, string TaskStatus);

public sealed record AssignQuestionnaireBatchResponse(bool Replayed, IReadOnlyList<AssignedQuestionnaire> Items);

public sealed record QuestionnaireVersionSummary(Guid QuestionnaireVersionId, string RespondentRole,
    string VersionNumber, string VersionStatus)
{
    public DateTime? PublishedAtUtc { get; init; }
}
public sealed record QuestionnaireSummary(Guid QuestionnaireId, string QuestionnaireCode, string Title,
    IReadOnlyList<QuestionnaireVersionSummary> Versions)
{
    public IReadOnlyList<QuestionnaireVersionRecommendation> RecommendedVersions { get; init; } = [];
}
public sealed record QuestionnaireVersionRecommendation(string RespondentRole, Guid? QuestionnaireVersionId);
public sealed record CaseTaskResponse(Guid TaskId, Guid CaseId, Guid QuestionnaireId,
    Guid QuestionnaireVersionId, string QuestionnaireTitle, string VersionNumber, string RespondentRole,
    uint AssignmentRound, bool IsRequired, string TaskStatus, DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc, DateTime? SubmittedAtUtc)
{
    public DateTime? CancelledAtUtc { get; init; }
    public Guid? CancelledByUserId { get; init; }
    public string? CancellationReason { get; init; }
}
