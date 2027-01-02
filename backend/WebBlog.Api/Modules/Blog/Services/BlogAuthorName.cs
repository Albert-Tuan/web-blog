using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Chuẩn hóa và khử email khỏi tên tác giả hiển thị công khai (QA-04):
/// - Giữ nguyên snapshot công khai hợp lệ hiện có (không đổi bài cũ khi user đổi DisplayName sau này).
/// - Nếu giá trị lưu là rỗng hoặc chứa '@' (dữ liệu legacy), ưu tiên DisplayName công khai của AuthorId,
///   sau đó fallback về "Thành viên {id}" hoặc "Thành viên" khi không có ID hợp lệ.
/// </summary>
internal static class BlogAuthorName
{
    public const string GenericFallback = "Thành viên";

    public static bool IsMissingOrEmail(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Contains('@', StringComparison.Ordinal);

    public static string FallbackForId(int? authorId) =>
        authorId is int aid ? $"Thành viên {aid}" : GenericFallback;

    public static string Resolve(string? storedAuthor, int? authorId, string? fallbackDisplayName)
    {
        if (!IsMissingOrEmail(storedAuthor))
            return storedAuthor!.Trim();

        if (!IsMissingOrEmail(fallbackDisplayName))
            return fallbackDisplayName!.Trim();

        return FallbackForId(authorId);
    }

    public static string ForNewSnapshot(string? actorDisplayName, int userId) =>
        !IsMissingOrEmail(actorDisplayName)
            ? actorDisplayName!.Trim()
            : FallbackForId(userId);

    public static async Task<string> ResolveAsync(
        BlogDbContext db, string? storedAuthor, int? authorId, CancellationToken ct)
    {
        if (!IsMissingOrEmail(storedAuthor))
            return storedAuthor!.Trim();

        string? displayName = null;
        if (authorId is int aid)
        {
            displayName = await db.Users.AsNoTracking()
                .Where(u => u.Id == aid && u.DeletedAt == null)
                .Select(u => u.DisplayName)
                .SingleOrDefaultAsync(ct);
        }

        return Resolve(storedAuthor, authorId, displayName);
    }

    public static async Task<Dictionary<int, string>> LoadFallbackDisplayNamesAsync(
        BlogDbContext db, IEnumerable<(string? Author, int? AuthorId)> rows, CancellationToken ct)
    {
        var missingAuthorIds = rows
            .Where(r => IsMissingOrEmail(r.Author) && r.AuthorId is int)
            .Select(r => r.AuthorId!.Value)
            .Distinct()
            .ToArray();

        if (missingAuthorIds.Length == 0)
            return [];

        var users = await db.Users.AsNoTracking()
            .Where(u => missingAuthorIds.Contains(u.Id) && u.DeletedAt == null)
            .Select(u => new { u.Id, u.DisplayName })
            .ToListAsync(ct);

        var result = new Dictionary<int, string>(users.Count);
        foreach (var user in users)
        {
            if (!IsMissingOrEmail(user.DisplayName))
                result[user.Id] = user.DisplayName.Trim();
        }
        return result;
    }
}
