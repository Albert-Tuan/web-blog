using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Host test thật cho module Identity: ASP.NET Core đầy đủ, SQLite file tạm mới mỗi suite.
/// Chỉ DB test mới dùng EnsureCreated; không đụng DB thật hay migration.
/// </summary>
public sealed class IdentityHost : WebApplicationFactory<Program>
{
    private readonly string database = Path.Combine(Path.GetTempPath(), $"identity-tests-{Guid.NewGuid():N}.db");
    internal P11Host.FakeMailSender Mail { get; } = new();

    public static string ApiContentRoot => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../../backend/WebBlog.Api"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseContentRoot(ApiContentRoot);
        // Pooling=False: đóng connection ngay, không cần ClearAllPools() toàn cục ảnh hưởng test khác.
        builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
        builder.ConfigureServices(services =>
        {
            services.Remove(services.Single(d => d.ServiceType == typeof(IMailSender)));
            services.AddSingleton<IMailSender>(Mail);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) File.Delete(database);
    }

    /// <summary>
    /// Schema test tạo một lần bằng EnsureCreated trên SQLite tạm.
    /// EnsureCreated có chạy HasData (xem SeedInvestigationTests), nên không seed tay ở đây.
    /// Không chạy cùng Migrate trên cùng file.
    /// </summary>
    public IdentityHost CreateSchema()
    {
        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreated();
        return this;
    }
}
