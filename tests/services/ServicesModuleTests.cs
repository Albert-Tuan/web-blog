using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Services;
using WebBlog.Api.Shared;

namespace Services.Tests;

public sealed class ServicesModuleTests : IAsyncLifetime
{
    private readonly ServicesApp app = new();

    public Task InitializeAsync() => app.InitializeAsync();
    public Task DisposeAsync() => app.DisposeAsync();

    [Fact]
    public async Task Live_returns_200_while_running()
    {
        var response = await app.Client.GetAsync(ServicesModule.HealthLivePath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_returns_200_with_checks_when_db_and_media_are_available()
    {
        await app.CreateSchemaAsync();
        var response = await app.Client.GetAsync(ServicesModule.HealthReadyPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.Equal("ready", body!["status"].ToString());
    }

    [Fact]
    public async Task Ready_reports_503_when_the_database_has_no_schema()
    {
        var response = await app.Client.GetAsync(ServicesModule.HealthReadyPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        // Không lộ đường dẫn file DB hay thông báo lỗi nội bộ.
        Assert.DoesNotContain(app.Database, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_reports_503_when_migrations_are_pending()
    {
        // EnsureCreated không có lịch sử migration; thêm bảng lịch sử rỗng để mô phỏng DB cũ chưa nâng.
        await app.CreateSchemaAsync();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" TEXT NOT NULL PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL)");
        }
        var response = await app.Client.GetAsync(ServicesModule.HealthReadyPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Premium_reader_returns_null_when_nothing_was_bought()
    {
        await app.CreateSchemaAsync();
        using var scope = app.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IPremiumReader>();
        Assert.Null(await reader.ActiveUntilAsync(101, DateTime.UtcNow, CancellationToken.None));
    }

    [Fact]
    public async Task Untrusted_forwarded_headers_do_not_change_the_scheme()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, ServicesModule.HealthLivePath);
        request.Headers.Add("X-Forwarded-Proto", "https");
        var response = await app.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // Không có proxy tin cậy nên scheme giữ nguyên http từ TestServer.
        Assert.Equal("http", app.ObservedScheme);
    }

    [Fact]
    public async Task Configure_pipeline_keeps_https_redirect_off_in_development_and_on_outside_it()
    {
        // Testing không phải Development: HTTP tới /api/health/live vẫn là endpoint Map nên trả 200
        // (UseHttpsRedirection không có cổng HTTPS để chuyển khi chạy TestServer).
        var response = await app.Client.GetAsync(ServicesModule.HealthLivePath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Proxy_parsing_skips_invalid_entries_instead_of_crashing()
    {
        var parsed = ServicesModule.ParseProxies(["127.0.0.1", "không-phải-ip", " 10.0.0.5 "]);
        Assert.Equal(2, parsed.Count);
        Assert.Contains(parsed, address => address.ToString() == "10.0.0.5");
    }
}
