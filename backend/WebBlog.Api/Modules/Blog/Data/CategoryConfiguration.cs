using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Data;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> category)
    {
        category.ToTable("Categories", table =>
        {
            table.HasCheckConstraint("CK_Categories_Name_Length", "length(\"Name\") BETWEEN 2 AND 80");
            table.HasCheckConstraint("CK_Categories_NormalizedName_NotEmpty", "length(\"NormalizedName\") > 0");
            table.HasCheckConstraint("CK_Categories_Description_Length", "length(\"Description\") <= 300");
            table.HasCheckConstraint("CK_Categories_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
        });

        category.Property(c => c.Name).HasMaxLength(80).IsRequired();
        category.Property(c => c.NormalizedName).HasMaxLength(160).IsRequired();
        category.HasIndex(c => c.NormalizedName).IsUnique();
        category.Property(c => c.Description).HasMaxLength(300).HasDefaultValue("").IsRequired();
        category.Property(c => c.CreatedAt).HasConversion(
            value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc)).IsRequired();
        category.Property(c => c.Version).HasDefaultValue(1).IsConcurrencyToken().IsRequired();

        category.HasData(new Category
        {
            Id = Category.UncategorizedId,
            Name = Category.UncategorizedName,
            NormalizedName = SearchKey.From(Category.UncategorizedName),
            Description = "",
            CreatedAt = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc),
            Version = 1,
        });
    }
}
