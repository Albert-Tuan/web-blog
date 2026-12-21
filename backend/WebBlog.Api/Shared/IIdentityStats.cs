namespace WebBlog.Api.Shared;

/// <summary>Thống kê tài khoản phục vụ dashboard. TV1 hiện thực trong IdentityModule.</summary>
public interface IIdentityStats
{
    Task<int> ActiveUsersAsync(CancellationToken ct);
}
