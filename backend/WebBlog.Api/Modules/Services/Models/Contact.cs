namespace WebBlog.Api.Modules.Services;

/// <summary>Một liên hệ do khách gửi từ trang /contact. Không cần tài khoản nên không có FK tới Users.</summary>
public class Contact
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";

    /// <summary>Tên + email + tiêu đề + nội dung đã chuẩn hóa, chỉ dùng để tìm kiếm.</summary>
    public string SearchText { get; set; } = "";

    public string Status { get; set; } = ContactStatus.New;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Tăng 1 mỗi lần sửa, để phát hiện hai Admin sửa cùng lúc.</summary>
    public int Version { get; set; } = 1;
}

/// <summary>Ba trạng thái và chiều được phép đổi: New → Read → Resolved (hoặc New → Resolved).</summary>
public static class ContactStatus
{
    public const string New = "New";
    public const string Read = "Read";
    public const string Resolved = "Resolved";

    public static bool CanChange(string from, string to) =>
        (from == New && (to == Read || to == Resolved))
        || (from == Read && to == Resolved);
}
