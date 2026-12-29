using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Blog.Models;

namespace WebBlog.Api.Modules.Blog.Data;

public sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> tag)
    {
        tag.ToTable("Tags", table =>
        {
            table.HasCheckConstraint("CK_Tags_Name_Length", "length(\"Name\") BETWEEN 1 AND 40");
            table.HasCheckConstraint("CK_Tags_NormalizedName_NotEmpty", "length(\"NormalizedName\") > 0");
        });

        tag.Property(t => t.Name).HasMaxLength(40).IsRequired();
        tag.Property(t => t.NormalizedName).HasMaxLength(80).IsRequired();
        tag.HasIndex(t => t.NormalizedName).IsUnique();

        tag.HasData(SeedPosts.SeedTags);
    }
}
