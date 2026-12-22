using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// F0: schema cũ chưa có IsActive/EmailConfirmed nên chưa thể đếm đúng.
/// P1 thay bằng truy vấn đếm user đã xác nhận và đang hoạt động.
/// </summary>
public sealed class IdentityStats : IIdentityStats
{
    public Task<int> ActiveUsersAsync(CancellationToken ct) => Task.FromResult(0);
}
