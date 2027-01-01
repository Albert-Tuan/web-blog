using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace Services.Tests;

/// <summary>Program thật (cookie, CSRF, policy Admin thật) trên SQLite tạm, có sẵn admin@, user@ và other@example.test.</summary>
public sealed class ApiHost : IAsyncDisposable
{
    public const string TmnCode = "TESTCODE";
    public const string HashSecret = "khoa-chi-dung-trong-test";
    private const string Password = "Mat-khau-test-123";

    private readonly string database = Path.Combine(Path.GetTempPath(), $"services-api-{Guid.NewGuid():N}.db");
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task StartAsync()
    {
        Factory = CreateFactory([]);
        await using var db = OpenDb();
        await db.Database.EnsureCreatedAsync();
        var hasher = new PasswordHasher<AppUser>();
        foreach (var (email, role) in new[]
            { ("admin@example.test", Role.AdminId), ("user@example.test", Role.UserId), ("other@example.test", Role.UserId) })
        {
            var now = DateTime.UtcNow;
            var user = new AppUser
            {
                Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = "Tài khoản test",
                SearchText = SearchKey.From(email), RoleId = role, EmailConfirmed = true, CreatedAt = now, UpdatedAt = now,
            };
            user.PasswordHash = hasher.HashPassword(user, Password);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
    }

    public WebApplicationFactory<Program> CreateFactory(Dictionary<string, string> settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
            builder.UseSetting("Contacts:RequestsPerMinute", "1000");
            builder.UseSetting("Payment:RequestsPerMinute", "1000");
            builder.UseSetting("Payment:Vnpay:TmnCode", TmnCode);
            builder.UseSetting("Payment:Vnpay:HashSecret", HashSecret);
            builder.UseSetting("Payment:Vnpay:BaseUrl", "https://sandbox.example.test/pay");
            builder.UseSetting("Payment:Vnpay:ReturnUrl", "https://devdiary.example.test/api/payments/vnpay/return");
            foreach (var (key, value) in settings) builder.UseSetting(key, value);
        });

    public HttpClient NewClient(WebApplicationFactory<Program>? factory = null) =>
        (factory ?? Factory).CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    public BlogDbContext OpenDb() => new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseSqlite($"Data Source={database};Pooling=False").Options);

    public async Task<int> UserIdAsync(string email)
    {
        await using var db = OpenDb();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    public async Task<HttpClient> LoginAsync(string email, WebApplicationFactory<Program>? factory = null)
    {
        var client = NewClient(factory);
        var response = await SendAsync(client, HttpMethod.Post, "/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        var csrf = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", csrf!["token"]);
        return await client.SendAsync(request);
    }

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        File.Delete(database);
    }
}
