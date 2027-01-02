namespace WebBlog.Api.Modules.Blog.Models;

/// <summary>Danh mục bài viết (mỗi bài thuộc đúng một danh mục; Id = 1 mặc định được bảo vệ khỏi xóa).</summary>
public class Category
{
    public const int UncategorizedId = 1;
    public const string UncategorizedName = "Chưa phân loại";

    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public int Version { get; set; } = 1;
}
