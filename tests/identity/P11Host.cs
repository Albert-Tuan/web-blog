using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Host API thật qua HTTPS cho một ca duy nhất: DB SQLite tạm riêng, schema EnsureCreated,
/// dispose dọn file. Mỗi ca tự tạo host để không phụ thuộc thứ tự chạy.
/// </summary>
internal sealed class P11Host : IAsyncDisposable
{
    /// <summary>Mail fake thu thư trong bộ nhớ; không gửi thư thật, không log token.</summary>
    public sealed class FakeMailSender : IMailSender
    {
        public List<(string Email, string Url)> Verifications { get; } = [];
        public List<string> PasswordChanges { get; } = [];
        public bool Fail { get; set; }
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct)
        {
            if (Fail) throw new MailUnavailableException();
            Verifications.Add((email, verificationUrl));
            return Task.CompletedTask;
        }
        public Task SendPasswordChangedAsync(string email, CancellationToken ct)
        {
            PasswordChanges.Add(email);
            return Task.CompletedTask;
        }
    }

    public FakeMailSender Mail { get; } = new();
    public Action<IWebHostBuilder>? ConfigureHost { get; set; }
    public Dictionary<string, string?> Settings { get; } = new();
    public bool FailMail { get; set; }

    public const string Password = "My long test passphrase 2026!";

    private readonly string database = Path.Combine(Path.GetTempPath(), $"p11-api-{Guid.NewGuid():N}.db");
    public string DatabasePath => database;

    private readonly WebApplicationFactory<Program> rootFactory = new();
    public WebApplicationFactory<Program> Factory { get; set; } = null!;
    public HttpClient Client { get; private set; } = null!;

    public async Task<P11Host> StartAsync(bool failMail = false)
    {
        Mail.Fail = failMail;
        Factory = rootFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Information");
            builder.UseContentRoot(IdentityHost.ApiContentRoot);
            builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
            builder.ConfigureServices(services =>
            {
                services.Remove(services.Single(d => d.ServiceType == typeof(IMailSender)));
                services.AddSingleton<IMailSender>(Mail);
            });
            foreach (var pair in Settings) builder.UseSetting(pair.Key, pair.Value);
            ConfigureHost?.Invoke(builder);
        });
        await using (var scope = Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync();
        Client = CreateClient();
        Client.BaseAddress = new Uri("https://localhost");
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

    /// <summary>Đăng ký P2 (202) → lấy token từ mail fake → xác minh → đăng nhập cấp phiên.</summary>
    public async Task<HttpResponseMessage> RegisterVerifyLoginAsync(string email, string password = Password)
    {
        var register = await SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Thành viên", password });
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        Assert.DoesNotContain("WebBlog.Auth=", register.Headers.TryGetValues("Set-Cookie", out var r) ? string.Join(";", r) : "");
        var mail = Assert.Single(Mail.Verifications, m => m.Email == email);
        var token = mail.Url.Split("token=", 2)[1];
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);
        return await SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password });
    }

    public async Task<BlogDbContext> OpenDbAsync() => await Task.FromResult(new BlogDbContext(
        new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options));

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Factory gốc sở hữu factory con và các client do chúng tạo.
            await rootFactory.DisposeAsync();
        }
        finally
        {
            File.Delete(database);
            File.Delete(database + "-wal");
            File.Delete(database + "-shm");
        }
    }
}
