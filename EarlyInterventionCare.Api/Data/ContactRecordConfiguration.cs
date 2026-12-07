using EarlyInterventionCare.Api.Data.Entities;
using EarlyInterventionCare.Api.Models.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EarlyInterventionCare.Api.Data;

internal sealed class ContactRecordConfiguration : IEntityTypeConfiguration<ContactRecord>
{
    public void Configure(EntityTypeBuilder<ContactRecord> e)
    {
        e.ToTable("contact_records", t =>
        {
            t.HasCheckConstraint("ck_contact_records_method", "contact_method IN ('PHONE', 'SMS', 'OTHER')");
            t.HasCheckConstraint("ck_contact_records_target", "contact_target IN ('PRIMARY_CONTACT', 'OTHER_FAMILY')");
            t.HasCheckConstraint("ck_contact_records_result", "contact_result IN ('CONTACTED', 'NO_ANSWER', 'NEEDS_FOLLOW_UP')");
            t.HasCheckConstraint("ck_contact_records_time", "contact_time >= '00:00:00' AND contact_time < '24:00:00'");
        });
        e.HasCharSet("utf8mb4").UseCollation("utf8mb4_unicode_ci");
        IdentityMapping.Uuid(e.Property(x => x.ContactRecordId), "contact_record_id");
        IdentityMapping.Uuid(e.Property(x => x.CaseId), "case_id");
        IdentityMapping.Uuid(e.Property(x => x.CreatedByUserId), "created_by_user_id");
        IdentityMapping.Uuid(e.Property(x => x.UpdatedByUserId), "updated_by_user_id");
        e.HasKey(x => x.ContactRecordId);
        // UC-08: composite source FK must retain the source Case, without changing contact behavior.
        e.HasAlternateKey(x => new { x.ContactRecordId, x.CaseId }).HasName("uq_contact_records_case");
        e.Property(x => x.ContactDate).HasColumnName("contact_date").HasColumnType("date").IsRequired();
        e.Property(x => x.ContactTime).HasColumnName("contact_time").HasColumnType("time(0)").IsRequired();
        Code(e.Property(x => x.ContactMethod), "contact_method", 16);
        Code(e.Property(x => x.ContactTarget), "contact_target", 24);
        Code(e.Property(x => x.ContactResult), "contact_result", 24);
        e.Property(x => x.Note).HasColumnName("note").HasColumnType("varchar(500)").HasMaxLength(500).IsRequired();
        e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("datetime(6)").IsRequired();
        e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("datetime(6)").IsRequired();
        e.HasIndex(x => new { x.CaseId, x.ContactDate, x.ContactTime, x.ContactRecordId })
            .HasDatabaseName("ix_contact_records_case_time");
        e.HasOne<CaseRecord>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_contact_records_case");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_contact_records_created_by_user");
        e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_contact_records_updated_by_user");
    }

    private static void Code(PropertyBuilder<string> p, string name, int length) => p.HasColumnName(name)
        .HasColumnType($"varchar({length})").HasMaxLength(length).HasCharSet("ascii").UseCollation("ascii_bin").IsRequired();
}
