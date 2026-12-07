namespace EarlyInterventionCare.Api.Data.Entities;

/// <summary>Append-only contact event; distinct from GuardianContact and QuestionnaireTask.</summary>
public sealed class ContactRecord
{
    public Guid ContactRecordId { get; set; }
    public Guid CaseId { get; set; }
    // Local business date/time in Asia/Taipei, not UTC audit timestamps.
    public DateOnly ContactDate { get; set; }
    public TimeOnly ContactTime { get; set; }
    public string ContactMethod { get; set; } = null!;
    public string ContactTarget { get; set; } = null!;
    public string ContactResult { get; set; } = null!;
    public string Note { get; set; } = null!;
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
