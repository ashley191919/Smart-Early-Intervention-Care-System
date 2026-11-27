using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EarlyInterventionCare.Api.Data;

internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> e)
    {
        e.ToTable("appointments", t =>
        {
            t.HasCheckConstraint("ck_appointments_type", "assessment_type IN ('INITIAL', 'FOLLOW_UP', 'OTHER', 'EARLY_INTERVENTION')");
            t.HasCheckConstraint("ck_appointments_status", "status IN ('SCHEDULED', 'CANCELLED')");
            t.HasCheckConstraint("ck_appointments_time", "assessment_time >= '00:00:00' AND assessment_time < '24:00:00'");
            t.HasCheckConstraint("ck_appointments_revision", "revision >= 1");
        });
        e.HasCharSet("utf8mb4").UseCollation("utf8mb4_unicode_ci");
        e.HasKey(x => x.AppointmentId);
        IdentityMapping.Uuid(e.Property(x => x.AppointmentId), "appointment_id");
        IdentityMapping.Uuid(e.Property(x => x.CaseId), "case_id");
        IdentityMapping.Uuid(e.Property(x => x.CreatedByUserId), "created_by_user_id");
        IdentityMapping.Uuid(e.Property(x => x.UpdatedByUserId), "updated_by_user_id");
        e.Property(x => x.AssessmentDate).HasColumnName("assessment_date").HasColumnType("date").IsRequired();
        e.Property(x => x.AssessmentTime).HasColumnName("assessment_time").HasColumnType("time(0)").IsRequired();
        AppointmentMapping.Code(e.Property(x => x.AssessmentType), "assessment_type", 24);
        AppointmentMapping.Code(e.Property(x => x.Status), "status", 16);
        e.Property(x => x.Note).HasColumnName("note").HasColumnType("varchar(500)").HasMaxLength(500);
        e.Property(x => x.Revision).HasColumnName("revision").HasColumnType("int unsigned").IsConcurrencyToken();
        e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("datetime(6)");
        e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("datetime(6)");
        e.Property(x => x.ActiveCaseId).HasColumnName("active_case_id").HasColumnType("char(36)")
            .HasCharSet("ascii").UseCollation("ascii_bin")
            .HasComputedColumnSql("CASE WHEN status = 'SCHEDULED' THEN case_id ELSE NULL END", stored: true);
        e.HasIndex(x => x.ActiveCaseId).IsUnique().HasDatabaseName("uq_appointments_active_case");
        e.HasIndex(x => new { x.CaseId, x.AssessmentDate, x.AssessmentTime, x.AppointmentId }).HasDatabaseName("ix_appointments_case_time");
        e.HasOne<CaseRecord>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_appointments_case");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_appointments_created_by_user");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_appointments_updated_by_user");
    }
}

internal sealed class AppointmentChangeConfiguration : IEntityTypeConfiguration<AppointmentChange>
{
    public void Configure(EntityTypeBuilder<AppointmentChange> e)
    {
        e.ToTable("appointment_changes", t =>
        {
            t.HasCheckConstraint("ck_appointment_changes_type", "change_type IN ('CREATED', 'UPDATED', 'CANCELLED')");
            t.HasCheckConstraint("ck_appointment_changes_revision", "revision >= 1");
            t.HasCheckConstraint("ck_appointment_changes_before", "(change_type = 'CREATED' AND before_snapshot_json IS NULL) OR (change_type <> 'CREATED' AND before_snapshot_json IS NOT NULL)");
        });
        e.HasCharSet("utf8mb4").UseCollation("utf8mb4_unicode_ci");
        e.HasKey(x => x.ChangeId);
        IdentityMapping.Uuid(e.Property(x => x.ChangeId), "change_id");
        IdentityMapping.Uuid(e.Property(x => x.AppointmentId), "appointment_id");
        IdentityMapping.Uuid(e.Property(x => x.ChangedByUserId), "changed_by_user_id");
        AppointmentMapping.Code(e.Property(x => x.ChangeType), "change_type", 16);
        e.Property(x => x.BeforeSnapshotJson).HasColumnName("before_snapshot_json").HasColumnType("json");
        e.Property(x => x.AfterSnapshotJson).HasColumnName("after_snapshot_json").HasColumnType("json").IsRequired();
        e.Property(x => x.ChangedAtUtc).HasColumnName("changed_at_utc").HasColumnType("datetime(6)");
        e.Property(x => x.Revision).HasColumnName("revision").HasColumnType("int unsigned");
        e.HasIndex(x => new { x.AppointmentId, x.Revision }).IsUnique().HasDatabaseName("uq_appointment_changes_revision");
        e.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_appointment_changes_appointment");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_appointment_changes_user");
    }
}

internal static class AppointmentMapping
{
    internal static void Code(PropertyBuilder<string> p, string name, int length) => p.HasColumnName(name)
        .HasColumnType($"varchar({length})").HasMaxLength(length).HasCharSet("ascii").UseCollation("ascii_bin").IsRequired();
}
