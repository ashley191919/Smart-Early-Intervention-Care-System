namespace EarlyInterventionCare.Api.Data.Entities;

// Provisioned by an authorized personnel source. Staff-facing APIs never write this record.
public sealed class MedicalPersonnelQualification
{
    public Guid UserId { get; set; }
    public Guid OrganizationId { get; set; }
    public string DisplayName { get; set; } = null!;
    public string ProfessionalType { get; set; } = null!;
    public string Specialty { get; set; } = null!;
    public bool QualifiedEvaluator { get; set; }
}
