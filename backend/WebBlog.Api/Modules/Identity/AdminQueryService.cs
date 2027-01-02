using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Bộ parse/validate tham số danh sách quản trị (D18) và truy vấn DB có projection,
/// AsNoTracking, sắp xếp ổn định theo Id cùng chiều. Không tải toàn bộ bảng vào bộ nhớ.
/// </summary>
public static class AdminQueryService
{
    public sealed record UserQuery(
        int Page, int PageSize, string? Search, bool? IsActive, bool? EmailConfirmed,
        string? Role, string SortBy, string SortOrder, bool OnlyAdmin);

    public sealed record RoleQuery(int Page, int PageSize, string? Search, string? Code, string SortBy, string SortOrder);

    public sealed record BadQuery(string Field);

    private const int MaxPageSize = 50;
    private static readonly string[] UserSorts = ["createdAt", "displayName", "email"];
    private static readonly string[] RoleSorts = ["code", "memberCount"];

    public static UserQuery? ParseUser(IQueryCollection query, bool onlyAdmin, out BadQuery? bad)
    {
        bad = null;
        if (!TryPage(query, out var page, out var pageSize, out bad)) return null;
        if (!TrySort(query, UserSorts, "createdAt", "desc", out var sortBy, out var sortOrder, out bad)) return null;

        var search = ReadSearch(query, out bad);
        if (bad is not null) return null;

        bool? isActive = null, emailConfirmed = null;
        string? role = onlyAdmin ? "Admin" : null;

        if (!onlyAdmin)
        {
            if (TryBool(query, "isActive", out var active, out bad)) isActive = active;
            if (bad is not null) return null;
            if (TryBool(query, "emailConfirmed", out var confirmed, out bad)) emailConfirmed = confirmed;
            if (bad is not null) return null;
            if (query.TryGetValue("role", out var roleValues))
            {
                var value = roleValues.ToString().Trim();
                if (value is not ("" or "User" or "Admin")) { bad = new BadQuery("role"); return null; }
                role = value.Length == 0 ? null : value;
            }
        }
        else
        {
            // /admin/admins luôn giới hạn role Admin; bộ lọc role/emailConfirmed không áp dụng.
            if (query.ContainsKey("role")) { bad = new BadQuery("role"); return null; }
            if (query.ContainsKey("emailConfirmed")) { bad = new BadQuery("emailConfirmed"); return null; }
            if (TryBool(query, "isActive", out var active, out bad)) isActive = active;
            if (bad is not null) return null;
        }

        return new UserQuery(page, pageSize, search, isActive, emailConfirmed, role, sortBy, sortOrder, onlyAdmin);
    }

    public static RoleQuery? ParseRole(IQueryCollection query, out BadQuery? bad)
    {
        bad = null;
        if (!TryPage(query, out var page, out var pageSize, out bad)) return null;
        if (!TrySort(query, RoleSorts, "code", "asc", out var sortBy, out var sortOrder, out bad)) return null;
        var search = ReadSearch(query, out bad);
        if (bad is not null) return null;
        string? code = null;
        if (query.TryGetValue("code", out var codeValues))
        {
            var value = codeValues.ToString().Trim();
            if (value is not ("" or "User" or "Admin")) { bad = new BadQuery("code"); return null; }
            code = value.Length == 0 ? null : value;
        }
        return new RoleQuery(page, pageSize, search, code, sortBy, sortOrder);
    }

    public static async Task<PageResult<AdminUserListItem>> UsersAsync(BlogDbContext db, UserQuery q, CancellationToken ct)
    {
        var search = q.Search is null ? null : SearchKey.From(q.Search);
        // Điện thoại đã chuẩn hóa 8–15 chữ số, có thể có '+' đầu; chuẩn hóa lại bằng SearchKey
        // để tìm được cả khi người dùng nhập có khoảng trắng/dấu.
        var phoneDigits = q.Search is null ? null : new string(q.Search.Where(char.IsAsciiDigit).ToArray());
        var phoneSearch = phoneDigits is { Length: > 0 } ? SearchKey.From(phoneDigits) : null;
        var baseRows = db.Users.AsNoTracking()
            .Where(u => u.DeletedAt == null)
            .Where(u => q.Role == null || db.Roles.Any(r => r.Id == u.RoleId && r.Code == q.Role))
            .Where(u => q.IsActive == null || u.IsActive == q.IsActive)
            .Where(u => q.EmailConfirmed == null || u.EmailConfirmed == q.EmailConfirmed)
            .Where(u => search == null
                || u.SearchText.Contains(search)
                || (u.PhoneNumber != null && u.PhoneNumber.ToUpper().Contains(search))
                || (u.PhoneNumber != null && phoneSearch != null
                    && u.PhoneNumber.Replace("+", "").Replace(" ", "").Replace("-", "").Replace(".", "").ToUpper().Contains(phoneSearch))
                || u.Email.ToUpper().Contains(search))
            .Select(u => new
            {
                u.Id, u.DisplayName, u.Email, u.IsActive, u.EmailConfirmed,
                HasPassword = u.PasswordHash != null && u.PasswordHash != "",
                u.CreatedAt, u.UpdatedAt, u.Version,
                RoleCode = db.Roles.Where(r => r.Id == u.RoleId).Select(r => r.Code).FirstOrDefault()
            });

        var total = await baseRows.CountAsync(ct);
        // Sắp xếp ổn định: cột đã chọn rồi Id cùng chiều sortOrder.
        var ordered = (q.SortBy, q.SortOrder) switch
        {
            ("displayName", "asc") => baseRows.OrderBy(x => x.DisplayName).ThenBy(x => x.Id),
            ("displayName", "desc") => baseRows.OrderByDescending(x => x.DisplayName).ThenByDescending(x => x.Id),
            ("email", "asc") => baseRows.OrderBy(x => x.Email).ThenBy(x => x.Id),
            ("email", "desc") => baseRows.OrderByDescending(x => x.Email).ThenByDescending(x => x.Id),
            ("createdAt", "asc") => baseRows.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            _ => baseRows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id),
        };

        // TryPage đã chặn offset > int.MaxValue; SafeSkip giữ an toàn cho caller trực tiếp.
        var raw = await ordered.Skip(SafeSkip(q.Page, q.PageSize)).Take(q.PageSize).ToListAsync(ct);
        var items = raw.Select(x => new AdminUserListItem(x.Id, x.DisplayName, x.Email, x.RoleCode,
            x.IsActive, x.EmailConfirmed, x.HasPassword, x.CreatedAt, x.UpdatedAt, x.Version)).ToList();
        return new PageResult<AdminUserListItem>(items, q.Page, q.PageSize, total, TotalPages(total, q.PageSize));
    }

    public static async Task<PageResult<RoleSummary>> RolesAsync(BlogDbContext db, RoleQuery q, CancellationToken ct)
    {
        var search = q.Search is null ? null : SearchKey.From(q.Search);
        
        var baseRows = db.Roles.AsNoTracking()
            .Where(r => q.Code == null || r.Code == q.Code)
            .Where(r => search == null || (r.Code + " " + r.Description).ToUpper().Contains(search))
            .Select(r => new
            {
                r.Id, r.Code, r.Description, r.IsSystem,
                MemberCount = db.Users.Count(u => u.RoleId == r.Id && u.DeletedAt == null)
            });
        var total = await baseRows.CountAsync(ct);
        var ordered = (q.SortBy, q.SortOrder) switch
        {
            ("memberCount", "asc") => baseRows.OrderBy(x => x.MemberCount).ThenBy(x => x.Id),
            ("memberCount", "desc") => baseRows.OrderByDescending(x => x.MemberCount).ThenByDescending(x => x.Id),
            ("code", "desc") => baseRows.OrderByDescending(x => x.Code).ThenByDescending(x => x.Id),
            _ => baseRows.OrderBy(x => x.Code).ThenBy(x => x.Id),
        };

        var raw = await ordered.Skip(SafeSkip(q.Page, q.PageSize)).Take(q.PageSize).ToListAsync(ct);
        var items = raw.Select(x => new RoleSummary(x.Id, x.Code, x.Description, x.IsSystem, x.MemberCount)).ToList();
        return new PageResult<RoleSummary>(items, q.Page, q.PageSize, total, TotalPages(total, q.PageSize));
    }

    private static bool TryPage(IQueryCollection query, out int page, out int pageSize, out BadQuery? bad)
    {
        page = 1; pageSize = 10; bad = null;
        if (query.TryGetValue("page", out var p))
        {
            if (!int.TryParse(p.ToString(), out page) || page < 1) { bad = new BadQuery("page"); return false; }
        }
        if (query.TryGetValue("pageSize", out var ps))
        {
            if (!int.TryParse(ps.ToString(), out pageSize) || pageSize < 1 || pageSize > MaxPageSize)
            { bad = new BadQuery("pageSize"); return false; }
        }
        // Tính offset bằng long để không overflow Int32 (wrap âm / OverflowException 500).
        if (((long)page - 1) * pageSize > int.MaxValue) { bad = new BadQuery("page"); return false; }
        return true;
    }

    private static int SafeSkip(int page, int pageSize) =>
        (int)Math.Min(((long)page - 1) * pageSize, int.MaxValue);

    private static int TotalPages(int total, int pageSize) =>
        total == 0 ? 0 : (int)(((long)total + pageSize - 1) / pageSize);

    private static bool TrySort(IQueryCollection query, string[] allowed, string defaultBy, string defaultOrder,
        out string sortBy, out string sortOrder, out BadQuery? bad)
    {
        sortBy = defaultBy; sortOrder = defaultOrder; bad = null;
        if (query.TryGetValue("sortBy", out var by))
        {
            var value = by.ToString().Trim();
            if (!allowed.Contains(value)) { bad = new BadQuery("sortBy"); return false; }
            sortBy = value;
        }
        if (query.TryGetValue("sortOrder", out var order))
        {
            var value = order.ToString().Trim().ToLowerInvariant();
            if (value is not ("asc" or "desc")) { bad = new BadQuery("sortOrder"); return false; }
            sortOrder = value;
        }
        if (query.TryGetValue("sort", out var legacy)) { bad = new BadQuery("sort"); return false; }
        if (query.TryGetValue("order", out var legacyOrder)) { bad = new BadQuery("order"); return false; }
        return true;
    }

    private static string? ReadSearch(IQueryCollection query, out BadQuery? bad)
    {
        bad = null;
        if (!query.TryGetValue("search", out var values)) return null;
        var value = values.ToString().Trim();
        if (value.Length > 100) { bad = new BadQuery("search"); return null; }
        return value.Length == 0 ? null : value;
    }

    private static bool TryBool(IQueryCollection query, string key, out bool? result, out BadQuery? bad)
    {
        result = null; bad = null;
        if (!query.TryGetValue(key, out var values)) return true;
        var raw = values.ToString().Trim().ToLowerInvariant();
        if (raw is "true" or "1") { result = true; return true; }
        if (raw is "false" or "0") { result = false; return true; }
        bad = new BadQuery(key);
        return false;
    }
}
