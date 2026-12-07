namespace EarlyInterventionCare.Api.Data.Entities;

internal sealed class AssessmentAssignmentSet
{
    public Guid CaseId { get; set; }
    public Guid OrganizationId { get; set; }
    public uint Revision { get; set; }
    public List<AssessmentAssignmentInterval> History { get; set; } = [];
}

internal sealed class AssessmentAssignmentInterval
{
    public Guid AssignmentId { get; set; }
    public Guid CaseId { get; set; }
    public Guid EvaluatorUserId { get; set; }
    public Guid AssignedByUserId { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public uint AssignedRevision { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public uint? RevokedRevision { get; set; }
}
