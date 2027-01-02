namespace WebBlog.Api.Modules.Blog.Models;

/// <summary>Thẻ dùng chung (mỗi khóa chuẩn hóa có một tên hiển thị chung duy nhất).</summary>
public class Tag
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";

    public ICollection<PostTag> PostTags { get; set; } = [];
}
