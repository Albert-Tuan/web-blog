using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Models;

namespace WebBlog.Api.Modules.Blog.Data;

public sealed class CommentConfiguration : IEntityTypeConfiguration<Comment>
{
    public void Configure(EntityTypeBuilder<Comment> comment)
    {
        comment.ToTable("Comments", table =>
        {
            table.HasCheckConstraint("CK_Comments_Body_Length", "length(\"Body\") BETWEEN 1 AND 2000");
            table.HasCheckConstraint("CK_Comments_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
            table.HasCheckConstraint("CK_Comments_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
        });

        comment.Property(c => c.AuthorName).HasMaxLength(80).IsRequired();
        comment.Property(c => c.Body).HasMaxLength(2000).IsRequired();
        comment.Property(c => c.SearchBody).IsRequired();
        comment.Property(c => c.Version).HasDefaultValue(1).IsConcurrencyToken().IsRequired();

        comment.Property(c => c.CreatedAt).HasConversion(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc)).IsRequired();
        comment.Property(c => c.UpdatedAt).HasConversion(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc)).IsRequired();
        comment.Property(c => c.DeletedAt).HasConversion(
            value => value,
            value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));

        comment.HasOne<Post>().WithMany().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Restrict);
        comment.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Restrict);

        comment.HasIndex(c => new { c.PostId, c.CreatedAt, c.Id }).HasDatabaseName("IX_Comments_Post_Created_Id");
        comment.HasIndex(c => c.UserId).HasDatabaseName("IX_Comments_User");
    }
}
