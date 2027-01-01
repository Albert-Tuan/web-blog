using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Services;

/// <summary>Cấu hình ba bảng Premium theo Schema-v1.2. BlogDbContext tự nạp các class này.</summary>
public sealed class PremiumPlanConfiguration : IEntityTypeConfiguration<PremiumPlan>
{
    public void Configure(EntityTypeBuilder<PremiumPlan> plan)
    {
        plan.ToTable("PremiumPlans", table =>
        {
            table.HasCheckConstraint("CK_PremiumPlans_PriceVnd", "typeof(\"PriceVnd\") = 'integer' AND \"PriceVnd\" >= 0");
            table.HasCheckConstraint("CK_PremiumPlans_DurationDays", "typeof(\"DurationDays\") = 'integer' AND \"DurationDays\" > 0");
            table.HasCheckConstraint("CK_PremiumPlans_IsActive_Bool", "\"IsActive\" IN (0, 1)");
        });
        plan.Property(p => p.Code).IsRequired();
        plan.HasIndex(p => p.Code).IsUnique();
        plan.Property(p => p.Name).IsRequired();
        plan.Property(p => p.IsActive).HasDefaultValue(true);
        plan.HasData(new PremiumPlan
        {
            Id = 1, Code = PremiumPlan.DefaultCode, Name = "Premium 30 ngày", PriceVnd = 29000, DurationDays = 30, IsActive = true,
        });
    }
}

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> payment)
    {
        payment.ToTable("Payments", table =>
        {
            table.HasCheckConstraint("CK_Payments_AmountVnd", "typeof(\"AmountVnd\") = 'integer' AND \"AmountVnd\" >= 0");
            table.HasCheckConstraint("CK_Payments_DurationDays", "typeof(\"DurationDays\") = 'integer' AND \"DurationDays\" > 0");
            table.HasCheckConstraint("CK_Payments_Status", "\"Status\" IN ('Pending', 'Paid', 'Failed')");
            table.HasCheckConstraint("CK_Payments_Version_Positive", "typeof(\"Version\") = 'integer' AND \"Version\" >= 1");
            table.HasCheckConstraint("CK_Payments_Paid_Has_PaidAt", "(\"Status\" = 'Paid') = (\"PaidAt\" IS NOT NULL)");
            table.HasCheckConstraint("CK_Payments_PaidAt_After_CreatedAt", "\"PaidAt\" IS NULL OR \"PaidAt\" >= \"CreatedAt\"");
            table.HasCheckConstraint("CK_Payments_UpdatedAt_After_CreatedAt", "\"UpdatedAt\" >= \"CreatedAt\"");
        });
        payment.Property(p => p.OrderRef).IsRequired();
        payment.HasIndex(p => p.OrderRef).IsUnique();
        payment.Property(p => p.ClientRequestId).IsRequired();
        payment.HasIndex(p => new { p.UserId, p.ClientRequestId }).IsUnique();
        payment.HasIndex(p => new { p.UserId, p.CreatedAt });
        payment.Property(p => p.Provider).IsRequired();
        payment.Property(p => p.Status).IsRequired();
        payment.Property(p => p.Version).HasDefaultValue(1).IsConcurrencyToken();
        // Một giao dịch thành công của cổng chỉ được dùng cho đúng một đơn.
        payment.HasIndex(p => new { p.Provider, p.ProviderTxnId }).IsUnique()
            .HasFilter("\"Status\" = 'Paid' AND \"ProviderTxnId\" IS NOT NULL")
            .HasDatabaseName("UX_Payments_Success");
        payment.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne(p => p.Plan).WithMany().HasForeignKey(p => p.PlanId).OnDelete(DeleteBehavior.Restrict);

        payment.Property(p => p.CreatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        payment.Property(p => p.UpdatedAt).HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        payment.Property(p => p.PaidAt).HasConversion(
            value => value, value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
    }
}

public sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    // Cố định 7 số lẻ để so sánh dạng chuỗi trong SQLite luôn đúng thứ tự thời gian.
    private const string Format = "yyyy-MM-dd HH:mm:ss.fffffff";

    public void Configure(EntityTypeBuilder<Subscription> subscription)
    {
        subscription.ToTable("Subscriptions", table =>
            table.HasCheckConstraint("CK_Subscriptions_EndsAt_After_StartsAt", "\"EndsAt\" > \"StartsAt\""));
        subscription.HasIndex(s => s.PaymentId).IsUnique();
        subscription.HasOne(s => s.Payment).WithOne(p => p.Subscription)
            .HasForeignKey<Subscription>(s => s.PaymentId).OnDelete(DeleteBehavior.Restrict);
        subscription.Property(s => s.StartsAt).HasConversion(value => ToText(value), text => FromText(text));
        subscription.Property(s => s.EndsAt).HasConversion(value => ToText(value), text => FromText(text));
    }

    private static string ToText(DateTime value) => value.ToString(Format, CultureInfo.InvariantCulture);

    private static DateTime FromText(string text) => DateTime.SpecifyKind(
        DateTime.ParseExact(text, Format, CultureInfo.InvariantCulture), DateTimeKind.Utc);
}
