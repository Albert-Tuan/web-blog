using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// BUG-18/19 regression: subject mismatch không lộ subject của provider/proof,
/// mọi lỗi callback trả mã công khai hạn chế và không làm thay đổi dữ liệu.
/// </summary>
public class GoogleCallbackRegressionTests
{
    private const string SiteOrigin = "https://localhost";

    private sealed class NoopMail : IMailSender
    {
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct) => Task.CompletedTask;
        public Task SendPasswordChangedAsync(string email, CancellationToken ct) => Task.CompletedTask;
    }

    [Theory]
    [InlineData("access_denied", "cancelled")]
    [InlineData("some_raw_provider_exception", "provider_error")]
    public async Task Provider_failure_redirects_with_only_public_error_code(string rawError, string publicError)
    {
        var p11 = new P11Host();
        p11.Settings["IdentityMail:PublicOrigin"] = "https://localhost";
        await using var host = await p11.StartAsync();
        using var client = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
        { AllowAutoRedirect = false, BaseAddress = new Uri(SiteOrigin) });
        using var response = await client.GetAsync($"/api/auth/google/complete?error={Uri.EscapeDataString(rawError)}",
            HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        var parsed = new Uri(new Uri(SiteOrigin), location);
        Assert.Equal("/auth/complete", parsed.AbsolutePath);
        var query = parsed.Query.TrimStart('?').Split('&')
            .ToDictionary(p => p.Split('=', 2)[0], p => p.Split('=', 2)[1]);
        Assert.Equal(publicError, Uri.UnescapeDataString(query["error"]));
        Assert.Single(query);
        Assert.DoesNotContain(rawError, location, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Subject_mismatch_rejects_without_leaking_subject_or_mutating_database()
    {
        using var provider = new GoogleOAuthTestProvider();
        provider.Resolve = _ => ("ALIEN_GOOGLE_SUB_SECRET", "atomic.google@example.test", true, "Google Atomic");
        await using var host = await new Host(provider).StartAsync();

        await SeedGoogleOnlyAsync(host.Base);
        await SignInAsGoogleOnlyAsync(host);
        using var setupStart = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup-start", null);
        Assert.Equal(HttpStatusCode.OK, setupStart.StatusCode);
        var startUrl = (await setupStart.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["startUrl"]!;
        using var redirect = await host.Client.GetAsync(startUrl, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);

        using var complete = await host.RunOAuthAsync(redirect.Headers.Location!);
        Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
        var location = complete.Headers.Location!.OriginalString;
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + location).AbsolutePath);
        var query = new Uri(SiteOrigin + location).Query.TrimStart('?').Split('&')
            .ToDictionary(p => p.Split('=', 2)[0], p => p.Split('=', 2)[1]);
        Assert.Equal("subject_mismatch", query["error"]);
        Assert.Single(query);
        Assert.DoesNotContain("ALIEN_GOOGLE_SUB_SECRET", location, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expected", query.Keys);
        Assert.DoesNotContain("actual", query.Keys);

        await using var db = await host.Base.OpenDbAsync();
        var user = await db.Users.SingleAsync();
        Assert.Null(user.PasswordHash);
        Assert.Equal(1, user.Version);
        Assert.Equal(1, await db.AuthSessions.CountAsync());
        Assert.Equal("google-atomic-sub", (await db.ExternalLogins.SingleAsync()).Subject);
    }

    private sealed class Host(GoogleOAuthTestProvider provider) : IAsyncDisposable
    {
        public P11Host Base { get; } = new();
        public HttpClient Client { get; private set; } = null!;
        public CookieContainer Cookies { get; } = new();

        public async Task<Host> StartAsync()
        {
            var options = new GoogleAuthOptions { ClientId = "test-google-client-id", ClientSecret = "test-google-client-secret" };
            Base.Settings["GoogleAuth:TestAuthority"] = provider.Authority;
            Base.Settings["GoogleAuth__TestAuthority"] = provider.Authority;
            Base.Settings["Authentication:Google:ClientId"] = options.ClientId;
            Base.Settings["Authentication:Google:ClientSecret"] = options.ClientSecret;
            Base.ConfigureHost = builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseContentRoot(IdentityHost.ApiContentRoot);
                builder.ConfigureServices(services =>
                {
                    services.Remove(services.Single(d => d.ServiceType == typeof(IMailSender)));
                    services.AddSingleton<IMailSender, NoopMail>();
                    services.AddSingleton(options);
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

        public async Task<HttpResponseMessage> RunOAuthAsync(Uri authorize)
        {
            using var providerRedirect = await Client.GetAsync(authorize, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, providerRedirect.StatusCode);
            using var signin = await Client.GetAsync(providerRedirect.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, signin.StatusCode);
            return await Client.GetAsync(signin.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
        }

        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            await Base.DisposeAsync();
            provider.Dispose();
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

    private static async Task SeedGoogleOnlyAsync(P11Host host)
    {
        await using var db = await host.OpenDbAsync();
        var now = DateTime.UtcNow;
        var user = new AppUser
        {
            Email = "atomic.google@example.test", NormalizedEmail = "ATOMIC.GOOGLE@EXAMPLE.TEST",
            DisplayName = "Google Atomic", SearchText = "GOOGLE ATOMIC ATOMIC.GOOGLE@EXAMPLE.TEST",
            RoleId = Role.UserId, IsActive = true, EmailConfirmed = true, DeletedAt = null,
            PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>()
                .HashPassword(new AppUser(), P11Host.Password),
            Version = 1, CreatedAt = now, UpdatedAt = now
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.ExternalLogins.Add(new ExternalLogin
        {
            UserId = user.Id, Provider = "Google", Subject = "google-atomic-sub", CreatedAt = now
        });
        await db.SaveChangesAsync();
    }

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
}
