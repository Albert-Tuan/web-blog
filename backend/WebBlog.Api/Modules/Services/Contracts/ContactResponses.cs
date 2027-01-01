namespace WebBlog.Api.Modules.Services;

/// <summary>Trả cho khách sau khi lưu xong.</summary>
public sealed record ContactCreated(int Id, string Status, DateTime CreatedAt);

/// <summary>Một dòng trong danh sách Admin, không kèm nội dung.</summary>
public sealed record ContactSummary(int Id, string Name, string Email, string Subject,
    string Status, DateTime CreatedAt, DateTime UpdatedAt, int Version);

/// <summary>Chi tiết cho Admin, có thêm nội dung.</summary>
public sealed record ContactDetail(int Id, string Name, string Email, string Subject, string Message,
    string Status, DateTime CreatedAt, DateTime UpdatedAt, int Version)
{
    public static ContactDetail From(Contact c) =>
        new(c.Id, c.Name, c.Email, c.Subject, c.Message, c.Status, c.CreatedAt, c.UpdatedAt, c.Version);
}
