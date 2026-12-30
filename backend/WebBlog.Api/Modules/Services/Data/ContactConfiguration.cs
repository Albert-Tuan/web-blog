using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace WebBlog.Api.Modules.Services;

/// <summary>Cấu hình bảng Contacts theo Schema-v1.2. BlogDbContext tự nạp class này.</summary>
public sealed class ContactConfiguration : IEntityTypeConfiguration<Contact>
{
    public void Configure(EntityTypeBuilder<Contact> contact)
    {
        contact.ToTable("Contacts", table =>
        {
            table.HasCheckConstraint("CK_Contacts_Name_Length", "length(\"Name\") BETWEEN 2 AND 80");
            table.HasCheckConstraint("CK_Contacts_Email_Length", "length(\"Email\") BETWEEN 1 AND 254");
            table.HasCheckConstraint("CK_Contacts_Subject_Length", "length(\"Subject\") BETWEEN 3 AND 150");
            table.HasCheckConstraint("CK_Contacts_Message_Length", "length(\"Message\") BETWEEN 10 AND 3000");
            table.HasCheckConstraint("CK_Contacts_Status", "\"Status\" IN ('New', 'Read', 'Resolved')");
            table.HasCheckConstraint("CK_Contacts_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
            table.HasCheckConstraint("CK_Contacts_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
        });
        contact.Property(c => c.Name).HasMaxLength(80).IsRequired();
        contact.Property(c => c.Email).HasMaxLength(254).IsRequired();
        contact.Property(c => c.Subject).HasMaxLength(150).IsRequired();
        contact.Property(c => c.Message).HasMaxLength(3000).IsRequired();
        contact.Property(c => c.SearchText).IsRequired();
        contact.Property(c => c.Status).HasDefaultValue(ContactStatus.New).IsRequired();
        contact.Property(c => c.Version).HasDefaultValue(1).IsConcurrencyToken();

        // SQLite không lưu múi giờ, nên khi đọc phải đánh dấu lại là UTC.
        contact.Property(c => c.CreatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        contact.Property(c => c.UpdatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
