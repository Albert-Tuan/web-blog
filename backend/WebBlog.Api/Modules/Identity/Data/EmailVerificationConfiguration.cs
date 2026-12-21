using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Identity.Data;

public sealed class EmailVerificationConfiguration : IEntityTypeConfiguration<EmailVerification>
{
    public void Configure(EntityTypeBuilder<EmailVerification> verification)
    {
        verification.ToTable("EmailVerifications");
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
