using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Modules.Identity.Models;

namespace WebBlog.Api.Modules.Identity.Data;

/// <summary>Cấu hình bảng Roles và seed hai vai trò hệ thống có ID xác định.</summary>
public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> role)
    {
        role.ToTable("Roles");
        role.HasKey(r => r.Id);
        role.Property(r => r.Id).ValueGeneratedNever();
        role.Property(r => r.Code).HasMaxLength(20).IsRequired();
        role.HasIndex(r => r.Code).IsUnique();
        role.Property(r => r.Description).HasMaxLength(200).IsRequired();
        role.Property(r => r.IsSystem).IsRequired();

        // Model-managed seed: cùng một nguồn cho DB test (EnsureCreated) và migration của TV3.
        role.HasData(
            new Role { Id = Role.UserId, Code = "User", Description = "Thành viên", IsSystem = true },
            new Role { Id = Role.AdminId, Code = "Admin", Description = "Quản trị viên", IsSystem = true });
    }
}
