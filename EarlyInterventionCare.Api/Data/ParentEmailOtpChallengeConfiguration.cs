
using EarlyInterventionCare.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EarlyInterventionCare.Api.Data;

internal sealed class ParentEmailOtpChallengeConfiguration : IEntityTypeConfiguration<ParentEmailOtpChallenge>
{
    public void Configure(EntityTypeBuilder<ParentEmailOtpChallenge> entity)
    {
        IdentityMapping.Table(entity, "parent_email_otp_challenges");
        entity.HasKey(e => e.ChallengeId);
        entity.Property(e => e.ChallengeId).HasColumnType("char(64)").HasCharSet("ascii").UseCollation("ascii_bin").ValueGeneratedNever();
        entity.Property(e => e.Email).HasMaxLength(254).IsRequired();
        entity.Property(e => e.NormalizedEmail).HasMaxLength(254).UseCollation("utf8mb4_bin").IsRequired();
        entity.Property(e => e.CodeHash).HasColumnType("binary(32)").IsRequired();
        entity.Property(e => e.Attempts).HasDefaultValue(0u).IsConcurrencyToken();
        entity.Property(e => e.SentAtUtc).IsConcurrencyToken();
        entity.Property(e => e.ConsumedAtUtc).IsConcurrencyToken();
        entity.HasIndex(e => new { e.NormalizedEmail, e.CreatedAtUtc }).HasDatabaseName("ix_parent_otp_email_created");
        entity.HasIndex(e => e.ExpiresAtUtc).HasDatabaseName("ix_parent_otp_expiry");
        GuardianMapping.Columns(entity);
    }
}
