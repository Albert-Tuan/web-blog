using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;

namespace BlogModule.Tests;

/// <summary>
/// Host test thật cho module Blog: ASP.NET Core đầy đủ, SQLite file tạm mới mỗi suite.
/// Chỉ DB test mới dùng EnsureCreated; không đụng DB thật hay migration.
/// </summary>
public sealed class BlogHost : WebApplicationFactory<Program>
{
    private readonly string database = Path.Combine(Path.GetTempPath(), $"blog-tests-{Guid.NewGuid():N}.db");

    public static string ApiContentRoot => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../../backend/WebBlog.Api"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseContentRoot(ApiContentRoot);
        builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) File.Delete(database);
    }

    public BlogHost CreateSchema()
    {
        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreated();
        return this;
    }
}
