using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Models;

namespace WebBlog.Api.Modules.Blog.Data;

/// <summary>
/// Cấu hình EF cho entity <see cref="Post"/> (B1: bỏ cột JSON Tags, đổi PublishedAt nullable,
/// bổ sung CategoryId, Status, IsPremium, ThumbnailUrl, Search*, UpdatedAt, DeletedAt, Version và CHECK).
/// </summary>
public static class PostMapping
{
    public static void Configure(EntityTypeBuilder<Post> post)
    {
        post.ToTable("Posts", table =>
        {
            table.HasCheckConstraint("CK_Posts_Title_Length", "length(trim(\"Title\")) BETWEEN 1 AND 200");
            table.HasCheckConstraint("CK_Posts_Excerpt_Length", "length(\"Excerpt\") <= 500");
            table.HasCheckConstraint("CK_Posts_Content_Length", "length(\"Content\") <= 100000");
            table.HasCheckConstraint("CK_Posts_Author_Length", "length(\"Author\") <= 254");
            table.HasCheckConstraint("CK_Posts_Status_Enum", "\"Status\" IN ('Draft', 'Published', 'Hidden')");
            table.HasCheckConstraint("CK_Posts_IsPremium_Bool", "\"IsPremium\" IN (0, 1)");
            table.HasCheckConstraint("CK_Posts_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
            table.HasCheckConstraint("CK_Posts_Published_Has_Date", "\"Status\" <> 'Published' OR \"PublishedAt\" IS NOT NULL");
        });

        post.Property(p => p.Title).HasMaxLength(200).IsRequired();
        post.Property(p => p.Excerpt).HasMaxLength(500).IsRequired();
        post.Property(p => p.Content).HasMaxLength(100000).IsRequired();
        post.Property(p => p.Author).HasMaxLength(254).IsRequired();
        post.Property(p => p.CategoryId).HasDefaultValue(Category.UncategorizedId).IsRequired();
        post.Property(p => p.Status).HasMaxLength(20).IsRequired();
        post.Property(p => p.IsPremium).HasDefaultValue(false).IsRequired();
        post.Property(p => p.ThumbnailUrl).HasMaxLength(500);
        post.Property(p => p.SearchTitle).IsRequired();
        post.Property(p => p.SearchExcerpt).IsRequired();
        post.Property(p => p.SearchContent).IsRequired();
        post.Property(p => p.Version).HasDefaultValue(1).IsConcurrencyToken().IsRequired();

        post.Property(p => p.PublishedAt).HasConversion(
            value => value,
            value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
        post.Property(p => p.UpdatedAt).HasConversion(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc)).IsRequired();
        post.Property(p => p.DeletedAt).HasConversion(
            value => value,
            value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));

        post.HasOne<AppUser>().WithMany().HasForeignKey(p => p.AuthorId).OnDelete(DeleteBehavior.SetNull);
        post.HasOne<Category>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);

        post.HasIndex(p => new { p.Status, p.PublishedAt, p.Id }).HasDatabaseName("IX_Posts_Status_Date_Id");
        post.HasIndex(p => new { p.AuthorId, p.UpdatedAt }).HasDatabaseName("IX_Posts_Author_Updated");
        post.HasIndex(p => p.CategoryId).HasDatabaseName("IX_Posts_Category");

        post.HasData(SeedPosts.All);
    }
}
