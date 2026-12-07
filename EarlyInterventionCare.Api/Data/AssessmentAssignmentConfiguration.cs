using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EarlyInterventionCare.Api.Data;

internal sealed class AssessmentAssignmentSetConfiguration : IEntityTypeConfiguration<AssessmentAssignmentSet>
{
    public void Configure(EntityTypeBuilder<AssessmentAssignmentSet> e)
    {
        e.ToTable("assessment_assignment_sets", t => t.HasCheckConstraint("ck_assessment_set_revision", "revision > 0"));
        e.HasKey(x => x.CaseId);
        IdentityMapping.Uuid(e.Property(x => x.CaseId), "case_id");
        IdentityMapping.Uuid(e.Property(x => x.OrganizationId), "organization_id");
        e.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        e.HasOne<CaseRecord>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AssessmentAssignmentIntervalConfiguration : IEntityTypeConfiguration<AssessmentAssignmentInterval>
{
    public void Configure(EntityTypeBuilder<AssessmentAssignmentInterval> e)
    {
        e.ToTable("assessment_assignment_intervals", t =>
        {
            t.HasCheckConstraint("ck_assessment_assigned_revision", "assigned_revision > 0");
            t.HasCheckConstraint("ck_assessment_revoke",
                "(revoked_revision IS NULL AND revoked_at_utc IS NULL AND revoked_by_user_id IS NULL) OR " +
                "(revoked_revision IS NOT NULL AND revoked_at_utc IS NOT NULL AND revoked_by_user_id IS NOT NULL " +
                "AND revoked_revision > assigned_revision AND revoked_at_utc >= assigned_at_utc)");
        });
        e.HasKey(x => x.AssignmentId);
        IdentityMapping.Uuid(e.Property(x => x.AssignmentId), "assignment_id");
        IdentityMapping.Uuid(e.Property(x => x.CaseId), "case_id");
        IdentityMapping.Uuid(e.Property(x => x.EvaluatorUserId), "evaluator_user_id");
        IdentityMapping.Uuid(e.Property(x => x.AssignedByUserId), "assigned_by_user_id");
        e.Property(x => x.RevokedByUserId).HasColumnName("revoked_by_user_id").HasColumnType("char(36)")
            .HasCharSet("ascii").UseCollation("ascii_bin");
        e.Property(x => x.AssignedAtUtc).HasColumnName("assigned_at_utc").HasColumnType("datetime(6)");
        e.Property(x => x.RevokedAtUtc).HasColumnName("revoked_at_utc").HasColumnType("datetime(6)");
        e.Property(x => x.AssignedRevision).HasColumnName("assigned_revision");
        e.Property(x => x.RevokedRevision).HasColumnName("revoked_revision");
        e.Property<int?>("ActiveSlot").HasColumnName("active_slot")
            .HasComputedColumnSql("CASE WHEN revoked_revision IS NULL THEN 1 ELSE NULL END", stored: true);
        e.HasIndex(nameof(AssessmentAssignmentInterval.CaseId), nameof(AssessmentAssignmentInterval.EvaluatorUserId), "ActiveSlot")
            .IsUnique().HasDatabaseName("uq_assessment_active_evaluator");
        e.HasIndex(x => new { x.EvaluatorUserId, x.RevokedRevision, x.CaseId }).HasDatabaseName("ix_assessment_evaluator_scope");
        e.HasOne<AssessmentAssignmentSet>().WithMany(x => x.History).HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.EvaluatorUserId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<User>().WithMany().HasForeignKey(x => x.RevokedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
