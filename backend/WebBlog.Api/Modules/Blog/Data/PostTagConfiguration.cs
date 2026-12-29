using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Blog.Models;

namespace WebBlog.Api.Modules.Blog.Data;

public sealed class PostTagConfiguration : IEntityTypeConfiguration<PostTag>
{
    public void Configure(EntityTypeBuilder<PostTag> postTag)
    {
        postTag.ToTable("PostTags", table =>
        {
            table.HasCheckConstraint("CK_PostTags_Position_Range", "typeof(\"Position\") = 'integer' AND \"Position\" BETWEEN 1 AND 10");
        });

        postTag.HasKey(pt => new { pt.PostId, pt.TagId });
        postTag.HasIndex(pt => new { pt.PostId, pt.Position }).IsUnique();
        postTag.HasIndex(pt => new { pt.TagId, pt.PostId }).HasDatabaseName("IX_PostTags_Tag_Post");

        postTag.HasOne(pt => pt.Post).WithMany(p => p.PostTags).HasForeignKey(pt => pt.PostId).OnDelete(DeleteBehavior.Cascade);
        postTag.HasOne(pt => pt.Tag).WithMany(t => t.PostTags).HasForeignKey(pt => pt.TagId).OnDelete(DeleteBehavior.Restrict);

        postTag.HasData(SeedPosts.SeedPostTags);
    }
}
