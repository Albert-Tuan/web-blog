using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Data;
using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Blog.Data;

/// <summary>
/// Cấu hình EF cho entity <see cref="Post"/>.
/// B0 chuyển nguyên khối cấu hình post hiện hành (kể cả seed) vào đây để Tv1 nối
/// <c>PostMapping.Configure(modelBuilder.Entity&lt;Post&gt;())</c> ở P0.4, trước khi B1 bỏ cột JSON.
/// Chưa gọi hàm này ở B0 và không sửa BlogDbContext.
/// </summary>
public static class PostMapping
{
    public static void Configure(EntityTypeBuilder<Post> post)
    {
        post.Property(p => p.Title).HasMaxLength(200).IsRequired();
        post.Property(p => p.Excerpt).HasMaxLength(500).IsRequired();
        post.Property(p => p.Content).HasMaxLength(100000).IsRequired();
        post.Property(p => p.Author).HasMaxLength(254).IsRequired();
        post.HasOne<AppUser>().WithMany().HasForeignKey(p => p.AuthorId).OnDelete(DeleteBehavior.SetNull);
        post.HasIndex(p => p.PublishedAt);
        post.Property(p => p.PublishedAt).HasConversion(
            value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        // EF Core stores this primitive collection as JSON in SQLite.
        post.Property(p => p.Tags).IsRequired();
        post.HasData(SeedPosts.All);
    }
}
