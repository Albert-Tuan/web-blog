using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Identity.Data;

public sealed class EmailVerificationConfiguration : IEntityTypeConfiguration<EmailVerification>
{
    public void Configure(EntityTypeBuilder<EmailVerification> verification)
    {
        verification.ToTable("EmailVerifications", table =>
        {
            table.HasCheckConstraint("CK_EmailVerifications_TokenHash_Length", "length(\"TokenHash\") BETWEEN 1 AND 64");
            table.HasCheckConstraint("CK_EmailVerifications_ExpiresAt_After_CreatedAt", "\"ExpiresAt\" > \"CreatedAt\"");
            table.HasCheckConstraint("CK_EmailVerifications_UsedAt_Range",
                "\"UsedAt\" IS NULL OR (\"UsedAt\" >= \"CreatedAt\" AND \"UsedAt\" < \"ExpiresAt\")");
            table.HasCheckConstraint("CK_EmailVerifications_RevokedAt_Range",
                "\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"CreatedAt\"");
            table.HasCheckConstraint("CK_EmailVerifications_UsedAt_RevokedAt_MutuallyExclusive",
                "\"UsedAt\" IS NULL OR \"RevokedAt\" IS NULL");
        });
        verification.HasKey(v => v.Id);
        verification.Property(v => v.TokenHash).HasMaxLength(64).IsRequired();
        verification.HasIndex(v => v.TokenHash).IsUnique();

        // Ngày UTC nullable: dùng lại được cho cột nullable của SQLite.
        var utc = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
            value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        var utcNullable = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>(
            value => value, value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
        verification.Property(v => v.ExpiresAt).HasConversion(utc);
        verification.Property(v => v.CreatedAt).HasConversion(utc);
        verification.Property(v => v.UsedAt).HasConversion(utcNullable);
        verification.Property(v => v.RevokedAt).HasConversion(utcNullable);

        verification.HasOne<AppUser>().WithMany().HasForeignKey(v => v.UserId).OnDelete(DeleteBehavior.Cascade);
        verification.HasIndex(v => v.UserId);
        verification.HasIndex(v => v.ExpiresAt);
    }
}
