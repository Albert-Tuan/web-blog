namespace WebBlog.Api.Modules.Identity.Models;

/// <summary>Vai trò hệ thống cố định. Seed bằng HasData để DB test và migration dùng chung một nguồn.</summary>
public class Role
{
    // ID cố định là hợp đồng với API và migration, không đổi.
    public const int UserId = 1;
    public const int AdminId = 2;

    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsSystem { get; set; } = true;
}
