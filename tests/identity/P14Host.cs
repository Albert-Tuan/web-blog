using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Host API thật cho P14 với hai tài nguyên CHỈ có trong test host
/// (<c>/test/actor</c>, <c>/test/admin-only</c>) dùng middleware, cookie và policy thật.
/// Không thêm endpoint nào vào project API.
/// </summary>
internal sealed class P14Host : IAsyncDisposable
{
    public const string Password = P11Host.Password;
    public const string AdminOnlyPath = "/test/admin-only";
    public const string ActorPath = "/test/actor";

    private readonly string database = Path.Combine(Path.GetTempPath(), $"p14-api-{Guid.NewGuid():N}.db");

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public P11Host.FakeMailSender Mail { get; } = new();

    public async Task<P14Host> StartAsync()
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseContentRoot(IdentityHost.ApiContentRoot);
            builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
            builder.ConfigureServices(services =>
            {
                services.Remove(services.Single(d => d.ServiceType == typeof(IMailSender)));
                services.AddSingleton<IMailSender>(Mail);
            });
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new TestRouteFilter()));
        });
        await using (var scope = Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync();
        Client = CreateClient();
        return this;
    }

    public HttpClient CreateClient() =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    /// <summary>P2: register 202 → verify bằng mail fake → login cấp phiên.</summary>
    public async Task<HttpResponseMessage> RegisterVerifyLoginAsync(string email, string password = Password)
    {
        var register = await SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Thành viên", password });
        Assert.Equal(System.Net.HttpStatusCode.Accepted, register.StatusCode);
        var mail = Assert.Single(Mail.Verifications, m => m.Email == email);
        var token = mail.Url.Split("token=", 2)[1];
        Assert.Equal(System.Net.HttpStatusCode.NoContent,
            (await SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);
        return await SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password });
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, HttpClient? client = null)
    {
        client ??= Client;
        var token = (await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf"))!["token"];
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }

    public async Task<(int? Id, string? DisplayName, bool IsAdmin, string? Name, string[] Roles)> ActorAsync(HttpClient? client = null)
    {
        var response = await (client ?? Client).GetAsync(ActorPath);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        var id = root.GetProperty("id");
        return (id.ValueKind == JsonValueKind.Null ? null : id.GetInt32(),
            root.GetProperty("displayName").GetString(),
            root.GetProperty("isAdmin").GetBoolean(), root.GetProperty("name").GetString(),
            root.GetProperty("roles").EnumerateArray().Select(r => r.GetString() ?? "").ToArray());
    }

    public async Task<BlogDbContext> OpenDbAsync() => await Task.FromResult(new BlogDbContext(
        new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options));

    /// <summary>
    /// Hạn của authentication ticket thật, giải mã từ Set-Cookie của login bằng data protector của host.
    /// Chỉ trả mốc thời gian, không lộ nội dung ticket.
    /// </summary>
    public string AuthenticationTicketExpiry(string setCookieHeader)
    {
        var auth = setCookieHeader.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Trim()).FirstOrDefault(part => part.StartsWith("WebBlog.Auth=", StringComparison.Ordinal));
        Assert.NotNull(auth);
        var value = Uri.UnescapeDataString(auth["WebBlog.Auth=".Length..].Split(';')[0]);
        using var scope = Factory.Services.CreateScope();
        // Dùng đúng TicketDataFormat mà handler cookie dùng, không tự ghép protector.
        var options = scope.ServiceProvider.GetRequiredService<
            Microsoft.Extensions.Options.IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = options.TicketDataFormat.Unprotect(value);
        Assert.NotNull(ticket);
        return ticket!.Properties.ExpiresUtc?.UtcDateTime.ToString("O") ?? "no-expiry";
    }

    public async ValueTask DisposeAsync()
    {
        if (Client is not null) Client.Dispose();
        if (Factory is not null) await Factory.DisposeAsync();
        if (File.Exists(database)) File.Delete(database);
    }

    /// <summary>Nối sau pipeline thật để hai đường dẫn thử không tồn tại ở API production.</summary>
    private sealed class TestRouteFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use(async (context, continuation) =>
            {
                if (context.Request.Path == ActorPath)
                {
                    var actor = context.RequestServices.GetRequiredService<ICurrentActor>().Value;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        id = actor.Id, displayName = actor.DisplayName, isAdmin = actor.IsAdmin,
                        name = context.User.Identity?.Name,
                        roles = context.User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToArray()
                    });
                    return;
                }
                if (context.Request.Path == AdminOnlyPath)
                {
                    if (context.User.Identity?.IsAuthenticated != true)
                    {
                        await context.ChallengeAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        return;
                    }
                    var authorization = context.RequestServices.GetRequiredService<IAuthorizationService>();
                    if (!(await authorization.AuthorizeAsync(context.User, null, IdentityModule.AdminOnlyPolicy)).Succeeded)
                    {
                        await context.ForbidAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        return;
                    }
                    context.Response.StatusCode = StatusCodes.Status200OK;
                    return;
                }
                await continuation();
            });
        };
    }
}
