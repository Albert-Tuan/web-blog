using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Identity.Data;

public sealed class ExternalLoginConfiguration : IEntityTypeConfiguration<ExternalLogin>
{
    public void Configure(EntityTypeBuilder<ExternalLogin> login)
    {
        login.ToTable("ExternalLogins", table =>
        {
            table.HasCheckConstraint("CK_ExternalLogins_Provider_Length", "length(\"Provider\") BETWEEN 1 AND 50");
            table.HasCheckConstraint("CK_ExternalLogins_Subject_Length", "length(\"Subject\") BETWEEN 1 AND 255");
        });
        login.HasKey(l => l.Id);
        login.Property(l => l.Provider).HasMaxLength(50).IsRequired();
        login.Property(l => l.Subject).HasMaxLength(255).IsRequired();
        login.Property(l => l.CreatedAt).HasConversion(
            value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        login.HasOne<AppUser>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        login.HasIndex(l => new { l.Provider, l.Subject }).IsUnique();
        login.HasIndex(l => new { l.UserId, l.Provider }).IsUnique();
    }
}
