namespace EarlyInterventionCare.Api.Data.Entities;

/// <summary>Append-only server-authored snapshot event in the Appointment write transaction.</summary>
public sealed class AppointmentChange
{
    public Guid ChangeId { get; set; }
    public Guid AppointmentId { get; set; }
    public string ChangeType { get; set; } = null!;
    public string? BeforeSnapshotJson { get; set; }
    public string AfterSnapshotJson { get; set; } = null!;
    public Guid ChangedByUserId { get; set; }
    public DateTime ChangedAtUtc { get; set; }
    public uint Revision { get; set; }
}
