using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EarlyInterventionCare.Api.Data;

internal sealed class FollowUpTaskConfiguration : IEntityTypeConfiguration<FollowUpTask>
{
    public void Configure(EntityTypeBuilder<FollowUpTask> e)
    {
        e.ToTable("follow_up_tasks", t =>
        {
            t.HasCheckConstraint("ck_follow_up_tasks_type", "task_type IN ('CONTACT', 'APPOINTMENT', 'FORM')");
            t.HasCheckConstraint("ck_follow_up_tasks_priority", "priority IN ('NORMAL', 'HIGH')");
            t.HasCheckConstraint("ck_follow_up_tasks_status", "status IN ('PENDING', 'COMPLETED', 'CANCELLED')");
            t.HasCheckConstraint("ck_follow_up_tasks_revision", "revision >= 1");
            t.HasCheckConstraint("ck_follow_up_tasks_source_type", "source_contact_record_id IS NULL OR task_type = 'CONTACT'");
        });
        e.HasCharSet("utf8mb4").UseCollation("utf8mb4_unicode_ci");
        e.HasKey(x => x.FollowUpTaskId);
        IdentityMapping.Uuid(e.Property(x => x.FollowUpTaskId), "follow_up_task_id");
        IdentityMapping.Uuid(e.Property(x => x.CaseId), "case_id");
        IdentityMapping.Uuid(e.Property(x => x.CreatedByUserId), "created_by_user_id");
        IdentityMapping.Uuid(e.Property(x => x.UpdatedByUserId), "updated_by_user_id");
        e.Property(x => x.SourceContactRecordId).HasColumnName("source_contact_record_id").HasColumnType("char(36)")
            .HasCharSet("ascii").UseCollation("ascii_bin").ValueGeneratedNever();
        e.Property(x => x.TaskName).HasColumnName("task_name").HasColumnType("varchar(100)").HasMaxLength(100).IsRequired();
        AppointmentMapping.Code(e.Property(x => x.TaskType), "task_type", 16);
        AppointmentMapping.Code(e.Property(x => x.Priority), "priority", 8);
        AppointmentMapping.Code(e.Property(x => x.Status), "status", 16);
        e.Property(x => x.DueDate).HasColumnName("due_date").HasColumnType("date");
        e.Property(x => x.Note).HasColumnName("note").HasColumnType("varchar(500)").HasMaxLength(500);
        e.Property(x => x.Revision).HasColumnName("revision").HasColumnType("int unsigned").IsConcurrencyToken();
        e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("datetime(6)");
        e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("datetime(6)");
        e.HasIndex(x => new { x.CaseId, x.Status, x.DueDate, x.FollowUpTaskId }).HasDatabaseName("ix_follow_up_tasks_case_due");
        e.HasIndex(x => new { x.SourceContactRecordId, x.CaseId }).HasDatabaseName("ix_follow_up_tasks_source_case");
        e.HasIndex(x => x.SourceContactRecordId).IsUnique().HasDatabaseName("uq_follow_up_tasks_source");
        e.HasOne<CaseRecord>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_follow_up_tasks_case");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_follow_up_tasks_created_by_user");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_follow_up_tasks_updated_by_user");
        e.HasOne<ContactRecord>().WithMany().HasForeignKey(x => new { x.SourceContactRecordId, x.CaseId })
            .HasPrincipalKey(x => new { x.ContactRecordId, x.CaseId }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_follow_up_tasks_source_case");
    }
}
