namespace EarlyInterventionCare.Api.Data.Entities;

/// <summary>Case follow-up work, independent of QuestionnaireTask and Case Status.</summary>
public sealed class FollowUpTask
{
    public Guid FollowUpTaskId { get; set; }
    public Guid CaseId { get; set; }
    public string TaskName { get; set; } = null!;
    public string TaskType { get; set; } = null!;
    public DateOnly DueDate { get; set; }
    public string Priority { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string? Note { get; set; }
    public Guid? SourceContactRecordId { get; set; }
    public uint Revision { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
