using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

public static class Paging
{
    /// <summary>Đếm tổng rồi lấy đúng một trang từ truy vấn đã lọc và sắp xếp.</summary>
    public static async Task<PageResult<T>> ToPageAsync<T>(this IQueryable<T> source, ListQuery query, CancellationToken ct)
    {
        var total = await source.CountAsync(ct);
        var items = await source.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(ct);
        var totalPages = (int)Math.Ceiling(total / (double)query.PageSize);
        return new PageResult<T>(items, query.Page, query.PageSize, total, totalPages);
    }
}
