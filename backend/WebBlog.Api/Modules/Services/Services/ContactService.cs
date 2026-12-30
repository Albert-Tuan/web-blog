using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

public enum ContactUpdateResult { Updated, NotFound, StaleVersion, InvalidChange }

/// <summary>Đọc và ghi bảng Contacts. Controller chỉ nhận request rồi gọi các hàm ở đây.</summary>
public class ContactService(BlogDbContext db, TimeProvider clock)
{
    public async Task<Contact> CreateAsync(CreateContactRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var contact = new Contact
        {
            Name = request.Name,
            Email = request.Email,
            Subject = request.Subject,
            Message = request.Message,
            SearchText = string.Join(' ',
                SearchKey.From(request.Name), SearchKey.From(request.Email),
                SearchKey.From(request.Subject), SearchKey.From(request.Message)),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Add(contact);
        await db.SaveChangesAsync(ct);
        return contact;
    }

    public async Task<PageResult<ContactSummary>> ListAsync(ContactQuery query, CancellationToken ct)
    {
        var contacts = db.Set<Contact>().AsNoTracking();

        // 1. Lọc và tìm kiếm
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = SearchKey.From(query.Search);
            contacts = contacts.Where(c => c.SearchText.Contains(search));
        }
        if (query.Status is not null)
            contacts = contacts.Where(c => c.Status == query.Status);
        if (query.FromDate is { } fromDate)
        {
            var from = fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            contacts = contacts.Where(c => c.CreatedAt >= from);
        }
        if (query.ToDate is { } toDate)
        {
            var end = toDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            contacts = contacts.Where(c => c.CreatedAt < end);
        }

        // 2. Đếm tổng sau khi lọc
        var total = await contacts.CountAsync(ct);

        // 3. Sắp xếp, thêm Id để thứ tự luôn cố định khi trùng giá trị
        contacts = (query.SortBy, query.SortOrder) switch
        {
            ("name", "asc") => contacts.OrderBy(c => c.Name).ThenBy(c => c.Id),
            ("name", _) => contacts.OrderByDescending(c => c.Name).ThenByDescending(c => c.Id),
            ("status", "asc") => contacts.OrderBy(c => c.Status).ThenBy(c => c.Id),
            ("status", _) => contacts.OrderByDescending(c => c.Status).ThenByDescending(c => c.Id),
            (_, "asc") => contacts.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id),
            _ => contacts.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id),
        };

        // 4. Lấy đúng một trang
        var items = await contacts
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(c => new ContactSummary(c.Id, c.Name, c.Email, c.Subject,
                c.Status, c.CreatedAt, c.UpdatedAt, c.Version))
            .ToListAsync(ct);

        var totalPages = (int)Math.Ceiling(total / (double)query.PageSize);
        return new PageResult<ContactSummary>(items, query.Page, query.PageSize, total, totalPages);
    }

    public Task<Contact?> FindAsync(int id, CancellationToken ct) =>
        db.Set<Contact>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);

    public async Task<(ContactUpdateResult Result, Contact? Contact)> UpdateStatusAsync(
        int id, UpdateContactStatusRequest request, CancellationToken ct)
    {
        var contact = await db.Set<Contact>().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (contact is null) return (ContactUpdateResult.NotFound, null);
        if (contact.Version != request.Version) return (ContactUpdateResult.StaleVersion, null);
        if (!ContactStatus.CanChange(contact.Status, request.Status)) return (ContactUpdateResult.InvalidChange, null);

        var now = clock.GetUtcNow().UtcDateTime;
        contact.Status = request.Status;
        contact.UpdatedAt = now > contact.CreatedAt ? now : contact.CreatedAt;
        contact.Version++;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Admin khác vừa lưu trước giữa lúc đọc và lúc ghi.
            return (ContactUpdateResult.StaleVersion, null);
        }
        return (ContactUpdateResult.Updated, contact);
    }
}
