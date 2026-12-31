using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Regression chính thức cho BUG-02 (atomicity) và TEST-01 (concurrent password setup).
/// Dùng GoogleOAuthTestProvider (Testing), SQLite thật và interceptor fault injection.
/// </summary>
public class GoogleSetupAtomicityTests
{
    private const string SiteOrigin = "https://localhost";
    private const string NewPassword = "My new strong passphrase 2026!";

    private sealed class FaultState
    {
        public bool Fail;
        public bool Hit;
    }

    private sealed class RevokeFaultInterceptor(FaultState state) : DbCommandInterceptor
    {
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result) => Check(command, result);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
            => ValueTask.FromResult(Check(command, result));
        private InterceptionResult<int> Check(DbCommand command, InterceptionResult<int> result)
        {
            if (state.Fail && command.CommandText.Contains("DELETE FROM \"AuthSessions\"", StringComparison.OrdinalIgnoreCase))
            {
                state.Hit = true;
                throw new InvalidOperationException("Injected fault: session revocation failed");
            }
            return result;
        }
    }

    private sealed class NoopMail : IMailSender
    {
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct) => Task.CompletedTask;
        public Task SendPasswordChangedAsync(string email, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Host : IAsyncDisposable
    {
        public P11Host Base { get; } = new();
        public FaultState Fault { get; } = new();
        public GoogleOAuthTestProvider Provider { get; } = new();
        public HttpClient Client { get; private set; } = null!;
        public CookieContainer Cookies { get; set; } = new();

        public async Task<Host> StartAsync(bool injectFault = false)
        {
            Provider.Resolve = _ => ("google-atomic-sub", "atomic.google@example.test", true, "Google Atomic");
            var options = new GoogleAuthOptions { ClientId = "test-google-client-id", ClientSecret = "test-google-client-secret" };
            Base.Settings["GoogleAuth:TestAuthority"] = Provider.Authority;
            Base.Settings["GoogleAuth__TestAuthority"] = Provider.Authority;
            Base.Settings["Authentication:Google:ClientId"] = "test-google-client-id";
            Base.Settings["Authentication:Google:ClientSecret"] = "test-google-client-secret";
            Base.Settings["Authentication__Google__ClientId"] = "test-google-client-id";
            Base.Settings["Authentication__Google__ClientSecret"] = "test-google-client-secret";
            Base.ConfigureHost = builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseContentRoot(IdentityHost.ApiContentRoot);
                builder.ConfigureServices(services =>
                {
                    services.Remove(services.Single(d => d.ServiceType == typeof(IMailSender)));
                    services.AddSingleton<IMailSender, NoopMail>();
                    services.AddSingleton(options);
                    services.Remove(services.Single(d => d.ServiceType == typeof(DbContextOptions<BlogDbContext>)));
                    services.AddDbContext<BlogDbContext>(o => o
                        .UseSqlite($"Data Source={Base.DatabasePath};Pooling=False;Foreign Keys=True")
                        .AddInterceptors(new RevokeFaultInterceptor(Fault)));
                });
            };
            await Base.StartAsync();
            Client = new HttpClient(new CookieHandler(
                Base.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri(SiteOrigin) }),
                () => Cookies)) { BaseAddress = new Uri(SiteOrigin) };
            return this;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body)
        {
            var token = (await Client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf"))!["token"];
            var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            request.Headers.Add("X-CSRF-TOKEN", token);
            return await Client.SendAsync(request);
        }

        public async Task<HttpResponseMessage> RunOAuthAsync()
        {
            using var setupStart = await SendAsync(HttpMethod.Post, "/api/me/password/setup-start", null);
            Assert.Equal(HttpStatusCode.OK, setupStart.StatusCode);
            var startUrl = (await JsonAsync(setupStart)).GetProperty("startUrl").GetString()!;
            using var challenge = await Client.GetAsync(startUrl, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
            var authorize = challenge.Headers.Location!;
            using var providerRedirect = await Client.GetAsync(authorize, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, providerRedirect.StatusCode);
            using var signin = await Client.GetAsync(providerRedirect.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, signin.StatusCode);
            // /api/auth/google/complete trả redirect /account?setup=1; cookie GoogleSetupProof được ghi.
            return await Client.GetAsync(signin.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
        }

        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            Provider.Dispose();
            await Base.DisposeAsync();
        }
    }

    private sealed class CookieHandler(HttpClient api, Func<CookieContainer> cookies) : HttpMessageHandler
    {
        private static readonly HttpClient Raw = new(new HttpClientHandler { AllowAutoRedirect = false });
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (!uri.IsAbsoluteUri) uri = new Uri(new Uri(SiteOrigin), uri);
            if (uri.Host == "localhost")
            {
                using var forward = new HttpRequestMessage(request.Method, uri.PathAndQuery);
                if (request.Headers.TryGetValues("X-CSRF-TOKEN", out var csrf))
                    forward.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", string.Join(",", csrf));
                forward.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
                foreach (var cookie in cookies().GetCookies(new Uri(SiteOrigin)).Cast<Cookie>())
                    forward.Headers.TryAddWithoutValidation("Cookie", $"{cookie.Name}={cookie.Value}");
                if (request.Content is not null) forward.Content = request.Content;
                var response = await api.SendAsync(forward, HttpCompletionOption.ResponseHeadersRead, ct);
                foreach (var raw in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
                {
                    var pair = raw.Split(';', 2)[0].Split('=', 2);
                    if (pair.Length != 2) continue;
                    // Cookie trùng tên (đặc biệt WebBlog.Csrf) phải được thay thế, không thêm bản sao cũ.
                    var existing = cookies().GetCookies(new Uri(SiteOrigin)).Cast<Cookie>()
                        .FirstOrDefault(c => c.Name == pair[0]);
                    if (existing is not null) { existing.Value = pair[1]; existing.Expired = false; }
                    else cookies().Add(new Cookie(pair[0], pair[1], "/", "localhost"));
                }
                return response;
            }
            using var forwardProvider = new HttpRequestMessage(request.Method, uri);
            var providerResponse = await Raw.SendAsync(forwardProvider, HttpCompletionOption.ResponseHeadersRead, ct);
            foreach (var raw in providerResponse.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
            {
                var pair = raw.Split(';', 2)[0].Split('=', 2);
                if (pair.Length == 2) cookies().Add(new Cookie(pair[0], pair[1], "/", "localhost"));
            }
            return providerResponse;
        }
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(raw) ? default : JsonDocument.Parse(raw).RootElement.Clone();
    }

    private static async Task SeedGoogleOnlyAsync(P11Host host)
    {
        await using var db = await host.OpenDbAsync();
        var now = DateTime.UtcNow;
        var user = new AppUser
        {
            Email = "atomic.google@example.test", NormalizedEmail = "ATOMIC.GOOGLE@EXAMPLE.TEST",
            DisplayName = "Google Atomic", SearchText = "GOOGLE ATOMIC ATOMIC.GOOGLE@EXAMPLE.TEST",
            RoleId = Role.UserId, IsActive = true, EmailConfirmed = true, DeletedAt = null,
            PasswordHash = null, Version = 1, CreatedAt = now, UpdatedAt = now
        };
        user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>().HashPassword(user, P11Host.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.ExternalLogins.Add(new ExternalLogin
        {
            UserId = user.Id, Provider = "Google", Subject = "google-atomic-sub", CreatedAt = now
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Đăng nhập thật để có cookie WebBlog.Auth, rồi chuyển user thành Google-only (xóa PasswordHash).</summary>
    private static async Task SignInAsGoogleOnlyAsync(Host host)
    {
        using var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "atomic.google@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await using var db = await host.Base.OpenDbAsync();
        var user = await db.Users.SingleAsync();
        user.PasswordHash = null;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Revoke_failure_rolls_back_password_version_updated_at_and_session()
    {
        var host = new Host();
        await using var _ = host;
        await host.StartAsync(injectFault: true);
        await SeedGoogleOnlyAsync(host.Base);
        await SignInAsGoogleOnlyAsync(host);

        using var complete = await host.RunOAuthAsync();
        Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
        Assert.Equal("/account?setup=1", complete.Headers.Location!.OriginalString);
        DateTime beforeUpdatedAt;
        await using (var db = await host.Base.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync();
            Assert.Null(user.PasswordHash);
            Assert.Equal(1, user.Version);
            beforeUpdatedAt = user.UpdatedAt;
        }

        host.Fault.Fail = true;
        using var fault = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup", new { newPassword = NewPassword });
        Assert.True(host.Fault.Hit);
        Assert.Equal(HttpStatusCode.InternalServerError, fault.StatusCode);
        Assert.Empty(fault.Headers.TryGetValues("Set-Cookie", out var values) ? values : []);

        await using var check = await host.Base.OpenDbAsync();
        var after = await check.Users.SingleAsync();
        Assert.Null(after.PasswordHash);
        Assert.Equal(1, after.Version);
        Assert.Equal(beforeUpdatedAt, after.UpdatedAt);
        Assert.Equal(1, await check.AuthSessions.CountAsync());
    }

    [Fact]
    public async Task Concurrent_setup_with_same_proof_commits_at_most_once()
    {
        // Mỗi vòng lặp dùng một Host hoàn toàn mới: cookie jar,proof và antiforgery sạch.
        async Task<Host> NewSetupHostAsync()
        {
            var h = new Host();
            await h.StartAsync();
            await SeedGoogleOnlyAsync(h.Base);
            await SignInAsGoogleOnlyAsync(h);
            using var complete = await h.RunOAuthAsync();
            Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
            return h;
        }

        async Task<(int Status, string Body)> CallAsync(Host h)
        {
            using var csrfInit = await h.SendAsync(HttpMethod.Get, "/api/auth/csrf", null);
            var csrf = (await csrfInit.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["token"];
            var cookies = string.Join("; ", h.Cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>().Select(c => $"{c.Name}={c.Value}"));
            using var http = h.Base.Factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false, BaseAddress = new Uri(SiteOrigin)
            });
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/password/setup")
            {
                Content = JsonContent.Create(new { newPassword = NewPassword })
            };
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            request.Headers.TryAddWithoutValidation("Cookie", cookies);
            request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            using var response = await http.SendAsync(request);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        for (var iteration = 0; iteration < 5; iteration++)
        {
            var host = await NewSetupHostAsync();
            await using var _ = host;
            var pair = await Task.WhenAll(CallAsync(host), CallAsync(host));
            var codes = pair.Select(x => x.Status).ToArray();
            Assert.True(codes.Count(code => code == 204) == 1, $"iter={iteration}: " + string.Join(", ", pair.Select(x => x.Status + ":" + x.Body)));
            var rejected = pair.Single(x => x.Status != 204);
            Assert.InRange(rejected.Status, 400, 401);

            await using var db = await host.Base.OpenDbAsync();
            var user = await db.Users.SingleAsync();
            Assert.NotNull(user.PasswordHash);
            Assert.Equal(2, user.Version);
            Assert.Equal(0, await db.AuthSessions.CountAsync());
        }
    }
}
