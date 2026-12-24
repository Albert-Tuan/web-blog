using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Data;
using WebBlog.Api.Modules.Identity.Models;

namespace WebBlog.Api.Data;

public class BlogDbContext(DbContextOptions<BlogDbContext> options) : DbContext(options)
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        // P1.6 đã khai 21 CHECK trong model khi official migration của TV3 còn pending.
        // Runtime --task migrate vẫn chạy được trên DB trống đến khi TV3 sinh migration mới.
        optionsBuilder.ConfigureWarnings(warnings => warnings.Ignore(
            Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));

    public DbSet<Post> Posts => Set<Post>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<EmailVerification> EmailVerifications => Set<EmailVerification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Post mapping do TV2 giữ trong Modules/Blog/Data/PostMapping.cs; nối đúng một lần ở P0.4.
        PostMapping.Configure(modelBuilder.Entity<Post>());

        var user = modelBuilder.Entity<AppUser>();
        user.ToTable("Users", table =>
        {
            table.HasCheckConstraint("CK_Users_Email_Length", "length(\"Email\") BETWEEN 1 AND 254");
            table.HasCheckConstraint("CK_Users_NormalizedEmail_Length", "length(\"NormalizedEmail\") BETWEEN 1 AND 254");
            table.HasCheckConstraint("CK_Users_DisplayName_Length", "length(\"DisplayName\") BETWEEN 2 AND 80");
            table.HasCheckConstraint("CK_Users_BirthYear_Range", "\"BirthYear\" IS NULL OR \"BirthYear\" >= 1900");
            table.HasCheckConstraint("CK_Users_Address_Length", "\"Address\" IS NULL OR length(\"Address\") <= 255");
            table.HasCheckConstraint("CK_Users_PhoneNumber_Length", "\"PhoneNumber\" IS NULL OR length(\"PhoneNumber\") <= 20");
            table.HasCheckConstraint("CK_Users_IsActive_Bool", "\"IsActive\" IN (0, 1)");
            table.HasCheckConstraint("CK_Users_EmailConfirmed_Bool", "\"EmailConfirmed\" IN (0, 1)");
            table.HasCheckConstraint("CK_Users_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
            table.HasCheckConstraint("CK_Users_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
        });
        user.Property(u => u.Email).HasMaxLength(254).IsRequired();
        user.Property(u => u.NormalizedEmail).HasMaxLength(254).IsRequired();
        user.HasIndex(u => u.NormalizedEmail).IsUnique();
        // Google-only có thể chưa có mật khẩu; bỏ ràng buộc NOT NULL cũ.
        user.Property(u => u.PasswordHash);
        user.Property(u => u.DisplayName).HasMaxLength(80).IsRequired();
        user.Property(u => u.Address).HasMaxLength(255);
        user.Property(u => u.PhoneNumber).HasMaxLength(20);
        user.Property(u => u.SearchText).IsRequired();
        user.Property(u => u.IsActive).HasDefaultValue(true);
        user.Property(u => u.RoleId).HasDefaultValue(Role.UserId);
        // Concurrency token do ứng dụng tăng; SQLite không tự sinh giá trị như rowversion.
        user.Property(u => u.Version).HasDefaultValue(1).IsConcurrencyToken();
        user.HasOne<Role>().WithMany().HasForeignKey(u => u.RoleId).OnDelete(DeleteBehavior.Restrict);
        user.Property(u => u.CreatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        user.Property(u => u.UpdatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        user.Property(u => u.DeletedAt).HasConversion(
            value => value, value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));

        var session = modelBuilder.Entity<AuthSession>();
        session.ToTable("AuthSessions", table =>
            table.HasCheckConstraint("CK_AuthSessions_Id_Length", "length(\"Id\") BETWEEN 1 AND 32"));
        session.Property(s => s.Id).HasMaxLength(32);
        session.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        session.HasIndex(s => s.ExpiresAt);
        session.Property(s => s.ExpiresAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        // Mỗi module tự đặt IEntityTypeConfiguration của mình; nối đúng một lần tại F0.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BlogDbContext).Assembly);
    }
}
