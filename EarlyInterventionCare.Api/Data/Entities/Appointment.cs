namespace EarlyInterventionCare.Api.Data.Entities;

public sealed class Appointment
{
    public Guid AppointmentId { get; set; }
    public Guid CaseId { get; set; }
    // Asia/Taipei business date/time; audit timestamps below are UTC.
    public DateOnly AssessmentDate { get; set; }
    public TimeOnly AssessmentTime { get; set; }
    public string AssessmentType { get; set; } = null!;
    public string? Note { get; set; }
    public string Status { get; set; } = null!;
    public uint Revision { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    // Technical generated column for the candidate one-SCHEDULED-per-Case rule.
    public Guid? ActiveCaseId { get; private set; }
}
