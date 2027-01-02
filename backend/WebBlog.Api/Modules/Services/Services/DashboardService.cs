using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>Số liệu trang quản trị. Số user và bài viết lấy qua interface của TV1, TV2, không đọc thẳng bảng của họ.</summary>
public class DashboardService(BlogDbContext db, IIdentityStats identity, IBlogStats blog)
{
    public async Task<DashboardResponse> GetAsync(CancellationToken ct)
    {
        // Chạy lần lượt vì một DbContext không chạy được hai truy vấn cùng lúc.
        var activeUsers = await identity.ActiveUsersAsync(ct);
        var publishedPosts = await blog.PublishedPostsAsync(ct);
        var paid = db.Set<Payment>().Where(p => p.Status == PaymentStatus.Paid);
        var paidOrders = await paid.CountAsync(ct);
        var revenue = await paid.SumAsync(p => p.AmountVnd, ct);
        var newContacts = await db.Set<Contact>().CountAsync(c => c.Status == ContactStatus.New, ct);
        return new DashboardResponse(activeUsers, publishedPosts, paidOrders, revenue, newContacts);
    }
}
