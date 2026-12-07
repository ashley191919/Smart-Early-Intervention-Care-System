using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EarlyInterventionCare.Api.Data;

internal sealed class MedicalPersonnelQualificationConfiguration : IEntityTypeConfiguration<MedicalPersonnelQualification>
{
    public void Configure(EntityTypeBuilder<MedicalPersonnelQualification> e)
    {
        IdentityMapping.Table(e, "medical_personnel_qualifications");
        e.ToTable("medical_personnel_qualifications", table => table.HasCheckConstraint(
            "ck_medical_personnel_professional_type", "professional_type IN ('DOCTOR', 'THERAPIST')"));
        e.HasKey(p => p.UserId);
        IdentityMapping.Uuid(e.Property(p => p.UserId), "user_id");
        IdentityMapping.Uuid(e.Property(p => p.OrganizationId), "organization_id");
        e.Property(p => p.DisplayName).HasColumnName("display_name").HasMaxLength(100).IsRequired();
        AppointmentMapping.Code(e.Property(p => p.ProfessionalType), "professional_type", 16);
        e.Property(p => p.Specialty).HasColumnName("specialty").HasMaxLength(100).IsRequired();
        e.Property(p => p.QualifiedEvaluator).HasColumnName("qualified_evaluator").HasDefaultValue(false);
        e.HasOne<User>().WithOne().HasForeignKey<MedicalPersonnelQualification>(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Organization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}
