using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Data;

namespace WebBlog.Api.Data;

public class BlogDbContext(DbContextOptions<BlogDbContext> options) : DbContext(options)
{
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuthSession> AuthSessions => Set<AuthSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Post mapping do TV2 giữ trong Modules/Blog/Data/PostMapping.cs; nối đúng một lần ở P0.4.
        PostMapping.Configure(modelBuilder.Entity<Post>());

        var user = modelBuilder.Entity<AppUser>();
        user.Property(u => u.Email).HasMaxLength(254).IsRequired();
        user.Property(u => u.NormalizedEmail).HasMaxLength(254).IsRequired();
        user.HasIndex(u => u.NormalizedEmail).IsUnique();
        user.Property(u => u.PasswordHash).IsRequired();
        user.Property(u => u.CreatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        var session = modelBuilder.Entity<AuthSession>();
        session.Property(s => s.Id).HasMaxLength(32);
        session.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        session.HasIndex(s => s.ExpiresAt);
        session.Property(s => s.ExpiresAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

        // Mỗi module tự đặt IEntityTypeConfiguration của mình; nối đúng một lần tại F0.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BlogDbContext).Assembly);
    }
}
