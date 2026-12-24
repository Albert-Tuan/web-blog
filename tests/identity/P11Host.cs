using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;

namespace Module.Tests;

/// <summary>
/// Host API thật qua HTTPS cho một ca duy nhất: DB SQLite tạm riêng, schema EnsureCreated,
/// dispose dọn file. Mỗi ca tự tạo host để không phụ thuộc thứ tự chạy.
/// </summary>
internal sealed class P11Host : IAsyncDisposable
{
    public const string Password = "My long test passphrase 2026!";

    private readonly string database = Path.Combine(Path.GetTempPath(), $"p11-api-{Guid.NewGuid():N}.db");

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;

    public async Task<P11Host> StartAsync()
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseContentRoot(IdentityHost.ApiContentRoot);
            builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
        });
        await using (var scope = Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync();
        Client = CreateClient();
        return this;
    }

    public HttpClient CreateClient() =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    /// <summary>Lấy token CSRF mới rồi gửi request ghi; antiforgery gắn với danh tính hiện tại.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, HttpClient? client = null)
    {
        client ??= Client;
        var token = (await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf"))!["token"];
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }

    public async Task<T> ReadAsync<T>(string path) =>
        (await Client.GetFromJsonAsync<T>(path))!;

    public void AssertSessionCookie(HttpResponseMessage response) =>
        Assert.Contains("WebBlog.Auth=", response.Headers.TryGetValues("Set-Cookie", out var values) ? string.Join(";", values) : "");

    public async Task<BlogDbContext> OpenDbAsync() => await Task.FromResult(new BlogDbContext(
        new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options));

    public async ValueTask DisposeAsync()
    {
        if (Client is not null) Client.Dispose();
        if (Factory is not null) await Factory.DisposeAsync();
        if (File.Exists(database)) File.Delete(database);
    }
}
