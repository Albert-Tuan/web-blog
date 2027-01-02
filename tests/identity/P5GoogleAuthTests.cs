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
/// P5 Google OAuth integration: luồng challenge/callback thật của handler ASP.NET Core
/// đi tới GoogleOAuthTestProvider (chỉ trong Testing), cookie thật, CSRF thật, SQLite tạm thật.
/// Không tự cài giao thức OAuth, không tạo endpoint giả trong production, không lưu token provider.
/// </summary>
public class P5GoogleAuthTests
{
    private const string SiteOrigin = "https://localhost";

    private sealed class GoogleHost : IAsyncDisposable
    {
        public P11Host Base { get; } = new();
        public WebApplicationFactory<Program> Factory { get; private set; } = null!;
        public GoogleOAuthTestProvider Provider { get; } = new();
        public HttpClient Client { get; private set; } = null!;
        public HttpClient Browser => Client;
        public CookieContainer Cookies { get; } = new();

        /// <param name="production">Chạy như web thật: không có nhánh Testing, chỉ tin cookie do handler ghi.</param>
        public async Task<GoogleHost> StartAsync(bool production = false)
        {
            var options = new WebBlog.Api.Modules.Identity.GoogleAuthOptions
            {
                ClientId = "test-google-client-id", ClientSecret = "test-google-client-secret"
            };
            Base.Settings["GoogleAuth:TestAuthority"] = Provider.Authority;
            Base.Settings["GoogleAuth__TestAuthority"] = Provider.Authority;
            Base.Settings["Authentication:Google:ClientId"] = "test-google-client-id";
            Base.Settings["Authentication:Google:ClientSecret"] = "test-google-client-secret";
            Base.Settings["Authentication__Google__ClientId"] = "test-google-client-id";
            Base.Settings["Authentication__Google__ClientSecret"] = "test-google-client-secret";
            Base.ConfigureHost = builder =>
            {
                if (production) builder.UseEnvironment("Production");
                builder.ConfigureServices(services =>
                {
                    services.AddSingleton(options);
                    // Production bỏ qua TestAuthority nên trỏ handler tới provider giả lập ngay tại đây.
                    if (production)
                        services.PostConfigure<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(
                            IdentityModule.GoogleScheme, google =>
                            {
                                google.AuthorizationEndpoint = Provider.Authority + "/authorize";
                                google.TokenEndpoint = Provider.Authority + "/token";
                                google.UserInformationEndpoint = Provider.Authority + "/userinfo";
                            });
                });
            };
            await Base.StartAsync();
            Factory = Base.Factory;
            Client = new HttpClient(new TestCookieHandler(
                Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri(SiteOrigin) }),
                Cookies, SiteOrigin)) { BaseAddress = new Uri(SiteOrigin) };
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

        /// <summary>Chạy trọn vẹn challenge → authorize → callback handler → /api/auth/google/complete → /auth/complete như trình duyệt.</summary>
        public Task<HttpResponseMessage> SignInAsync(string audience = "site", string? returnUrl = null,
            bool followRedirects = true) => RunOAuthAsync(
                $"/api/auth/google/start?audience={audience}"
                + (returnUrl is null ? "" : $"&returnUrl={Uri.EscapeDataString(returnUrl)}"), followRedirects);

        /// <summary>Chạy challenge do StartLink/StartPasswordSetup cấp kèm proof một lần trong session.</summary>
        public async Task<HttpResponseMessage> RunOAuthAsync(string start, bool followRedirects = true)
        {
            using var challenge = await Client.GetAsync(start, HttpCompletionOption.ResponseHeadersRead);
            if (challenge.StatusCode != HttpStatusCode.Redirect)
                throw new Exception("status=" + challenge.StatusCode + " uri=" + challenge.RequestMessage?.RequestUri);
            var authorize = challenge.Headers.Location ?? throw new Exception("No Location header on challenge.");
            Assert.Equal("/authorize", authorize.AbsolutePath);
            Assert.Equal(Provider.Port, authorize.Port);

            // Provider giả lập trả redirect về callback OAuth do handler xác minh state/correlation.
            using var providerRedirect = await Client.GetAsync(authorize, HttpCompletionOption.ResponseHeadersRead);
            if (providerRedirect.StatusCode != HttpStatusCode.Redirect)
                throw new Exception("callback " + providerRedirect.StatusCode + " " + await providerRedirect.Content.ReadAsStringAsync());
            var callback = providerRedirect.Headers.Location ?? throw new Exception("No Location header on callback.");

            // Trình duyệt theo redirect của provider tới /signin-google cùng correlation cookie (SameSite=Lax).
            using var signin = await Client.GetAsync(callback, HttpCompletionOption.ResponseHeadersRead);
            if (signin.StatusCode != HttpStatusCode.Redirect)
                throw new Exception("signin " + signin.StatusCode + " " + await signin.Content.ReadAsStringAsync());
            var completeApi = signin.Headers.Location ?? throw new Exception("No Location header on signin.");
            if (!followRedirects)
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    RequestMessage = signin.RequestMessage,
                    Headers = { Location = completeApi }
                };

            // Controller /api/auth/google/complete xử lý nghiệp vụ rồi chuyển về SPA /auth/complete?...
            using var complete = await Client.GetAsync(completeApi, HttpCompletionOption.ResponseHeadersRead);
            if (complete.StatusCode != HttpStatusCode.Redirect)
                throw new Exception("complete " + complete.StatusCode + " " + await complete.Content.ReadAsStringAsync());
            var final = complete.Headers.Location ?? throw new Exception("No Location header on complete.");
            if (!final.IsAbsoluteUri)
                return new HttpResponseMessage(HttpStatusCode.Redirect) { RequestMessage = complete.RequestMessage, Headers = { Location = final } };
            return new HttpResponseMessage(HttpStatusCode.Redirect) { RequestMessage = complete.RequestMessage, Headers = { Location = final } };
        }

        public async Task<string> CompletePathAsync(string audience = "site", string? returnUrl = null)
        {
            using var response = await SignInAsync(audience, returnUrl, followRedirects: true);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var loc = response.Headers.Location!;
            return loc.IsAbsoluteUri ? loc.PathAndQuery : (loc.OriginalString.StartsWith('/') ? loc.OriginalString : "/" + loc.OriginalString);
        }

        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            if (Factory is not null) await Factory.DisposeAsync();
            Provider.Dispose();
            await Base.DisposeAsync();
        }
    }

    /// <summary>
    /// Chuyển request giữa các bước OAuth tới WebApplicationFactory client thật (cùng DataProtection/key)
    /// và đồng bộ cookie WebBlog.External / WebBlog.Proof / WebBlog.Auth như trình duyệt.
    /// </summary>
    private sealed class TestCookieHandler(HttpClient api, CookieContainer cookies, string origin) : HttpMessageHandler
    {
        private static readonly HttpClient Raw = new(new HttpClientHandler { AllowAutoRedirect = false });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (!uri.IsAbsoluteUri) uri = new Uri(new Uri(origin), uri);
            if (uri.Host == "localhost" && (uri.Scheme == "https" || uri.IsLoopback))
            {
                using var forward = new HttpRequestMessage(request.Method, uri.PathAndQuery);
                if (request.Headers.TryGetValues("X-CSRF-TOKEN", out var csrf))
                    forward.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", string.Join(",", csrf));
                forward.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
                foreach (var cookie in cookies.GetCookies(new Uri(origin)).Cast<Cookie>())
                    forward.Headers.TryAddWithoutValidation("Cookie", $"{cookie.Name}={cookie.Value}");
                if (request.Content is not null) forward.Content = request.Content;
                var response = await api.SendAsync(forward, HttpCompletionOption.ResponseHeadersRead, ct);

                foreach (var raw in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
                {
                    var pair = raw.Split(';', 2)[0].Split('=', 2);
                    if (pair.Length == 2) cookies.Add(new Cookie(pair[0], pair[1], "/", "localhost"));
                }
                return response;
            }
            using var forwardProvider = new HttpRequestMessage(request.Method, uri);
            var providerResponse = await Raw.SendAsync(forwardProvider, HttpCompletionOption.ResponseHeadersRead, ct);
            foreach (var raw in providerResponse.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
            {
                var pair = raw.Split(';', 2)[0].Split('=', 2);
                if (pair.Length == 2) cookies.Add(new Cookie(pair[0], pair[1], "/", "localhost"));
            }
            return providerResponse;
        }
    }

    [Fact]
    public async Task Production_sign_in_creates_member_and_session()
    {
        await using var host = await new GoogleHost().StartAsync(production: true);
        var path = await host.CompletePathAsync();
        Assert.DoesNotContain("error=", path);

        await using var db = await host.Base.OpenDbAsync();
        var login = await db.ExternalLogins.SingleAsync();
        Assert.Equal("google-sub-1", login.Subject);
        Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == login.UserId));
        Assert.True((await db.Users.SingleAsync(u => u.Id == login.UserId)).EmailConfirmed);
    }

    [Fact]
    public async Task Production_rejects_identity_sent_in_query()
    {
        await using var host = await new GoogleHost().StartAsync(production: true);
        using var response = await host.Client.GetAsync("/api/auth/google/complete?provider=Google&purpose=signin"
            + "&subject=forged&email=forged%40example.test&emailVerified=true", HttpCompletionOption.ResponseHeadersRead);
        Assert.Contains("error=invalid_state", response.Headers.Location!.OriginalString);

        await using var db = await host.Base.OpenDbAsync();
        Assert.False(await db.ExternalLogins.AnyAsync());
        Assert.False(await db.AuthSessions.AnyAsync());
    }

    private static async Task SeedUserAsync(P11Host host, string email, string name, int roleId = 1,
        bool active = true, bool confirmed = true, bool deleted = false, string? password = P11Host.Password)
    {
        await using var db = await host.OpenDbAsync();
        var now = DateTime.UtcNow;
        var user = new AppUser
        {
            Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = name,
            SearchText = AccountNormalization.BuildSearchText(name, email),
            RoleId = roleId, IsActive = active, EmailConfirmed = confirmed,
            DeletedAt = deleted ? now : null,
            Version = 1, CreatedAt = now, UpdatedAt = now
        };
        if (password is not null)
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>().HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
    }

    private static async Task<string> QueryAsync(string pathAndQuery) =>
        System.Web.HttpUtility.ParseQueryString(new Uri(SiteOrigin + pathAndQuery).Query)["error"] ?? "";

    private static async Task<Dictionary<string, object?>> JsonAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Dictionary<string, object?>>())!;

    private static bool IsJsonTrue(object? value) =>
        value is JsonElement element ? element.ValueKind == JsonValueKind.True : value?.ToString() == "True";

    [Fact]
    public async Task Unconfigured_returns_503_and_login_shows_unconfigured_state()
    {
        await using var host = await new P11Host().StartAsync();
        var config = await host.Client.GetFromJsonAsync<Dictionary<string, bool>>("/api/auth/google/config");
        Assert.False(config!["enabled"]);
        var start = await host.Client.GetAsync("/api/auth/google/start?audience=site");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, start.StatusCode);
        Assert.Equal("google_unconfigured", (await JsonAsync(start))["code"]?.ToString());
        var linkStatus = await host.SendAsync(HttpMethod.Post, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.Unauthorized, linkStatus.StatusCode);
    }

    [Fact]
    public async Task New_google_identity_creates_passwordless_confirmed_user_and_session()
    {
        await using var host = await new GoogleHost().StartAsync();
        Assert.True((await host.Client.GetFromJsonAsync<Dictionary<string, bool>>("/api/auth/google/config"))!["enabled"]);

        var complete = await host.CompletePathAsync();
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + complete).AbsolutePath);
        Assert.Contains("returnUrl=%2Faccount", complete);
        Assert.DoesNotContain("error=", complete);
        Assert.Contains(host.Cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>(),
            c => c.Name == "WebBlog.Auth" && !string.IsNullOrEmpty(c.Value));

        var me = await host.SendAsync(HttpMethod.Get, "/api/auth/me", null);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var user = await me.Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.Equal("google@example.test", user!.Email);
        Assert.Equal("Bình Google", user.DisplayName);
        Assert.Equal("User", user.Role);
        Assert.True(user.EmailConfirmed);
        Assert.False(user.HasPassword);

        await using var db = await host.Base.OpenDbAsync();
        var linked = await db.ExternalLogins.SingleAsync();
        Assert.Equal("Google", linked.Provider);
        Assert.Equal("google-sub-1", linked.Subject);
        Assert.Equal(user.Id, linked.UserId);
        Assert.Null((await db.Users.SingleAsync(u => u.Id == user.Id)).PasswordHash);
        Assert.Empty(host.Base.Mail.Verifications);
    }

    [Fact]
    public async Task Existing_google_identity_signs_in_same_user_without_duplicating()
    {
        await using var host = await new GoogleHost().StartAsync();
        await host.SignInAsync();
        var first = await (await host.SendAsync(HttpMethod.Get, "/api/auth/me", null))
            .Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();

        await host.SignInAsync();
        var second = await (await host.SendAsync(HttpMethod.Get, "/api/auth/me", null))
            .Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.Equal(first!.Id, second!.Id);

        await using var db = await host.Base.OpenDbAsync();
        Assert.Equal(1, await db.Users.CountAsync());
        Assert.Equal(1, await db.ExternalLogins.CountAsync());
    }

    [Fact]
    public async Task Unverified_email_is_rejected_and_creates_nothing()
    {
        await using var host = await new GoogleHost().StartAsync();
        host.Provider.Resolve = _ => ("unverified-sub", "new@example.test", false, "Mới");
        var complete = await host.CompletePathAsync();
        Assert.Equal("email_unverified", await QueryAsync(complete));
        await using var db = await host.Base.OpenDbAsync();
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.ExternalLogins.CountAsync());
    }

    [Fact]
    public async Task Email_conflict_never_auto_links_existing_account()
    {
        await using var host = await new GoogleHost().StartAsync();
        await SeedUserAsync(host.Base, "local@example.test", "Local User");
        host.Provider.Resolve = _ => ("conflict-sub", "local@example.test", true, "Local User");
        var complete = await host.CompletePathAsync();
        Assert.Equal("email_conflict", await QueryAsync(complete));
        await using var db = await host.Base.OpenDbAsync();
        Assert.Equal(1, await db.Users.CountAsync());
        Assert.Equal(0, await db.ExternalLogins.CountAsync());
    }

    [Theory]
    [InlineData(false, true, false, "account_unavailable")]
    [InlineData(true, false, false, "email_unconfirmed")]
    [InlineData(true, true, true, "account_unavailable")]
    public async Task Locked_unconfirmed_or_deleted_linked_account_cannot_sign_in(
        bool active, bool confirmed, bool deleted, string expectedError)
    {
        await using var host = await new GoogleHost().StartAsync();
        await SeedUserAsync(host.Base, "google@example.test", "Bình Google", active: active, confirmed: confirmed, deleted: deleted);
        await using (var db = await host.Base.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync();
            db.ExternalLogins.Add(new ExternalLogin { UserId = user.Id, Provider = "Google", Subject = "google-sub-1", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var complete = await host.CompletePathAsync();
        Assert.Equal(expectedError, await QueryAsync(complete));
    }

    [Fact]
    public async Task Provider_cancellation_and_failure_show_safe_errors()
    {
        await using var host = await new GoogleHost().StartAsync();
        host.Provider.Cancellation = true;
        Assert.Equal("cancelled", await QueryAsync(await host.CompletePathAsync()));

        host.Provider.Cancellation = false;
        host.Provider.FailToken = true;
        var error = await QueryAsync(await host.CompletePathAsync());
        Assert.Equal("provider_error", error);
    }

    [Fact]
    public async Task Admin_audience_rejects_google_user_without_elevation()
    {
        await using var host = await new GoogleHost().StartAsync();
        var complete = await host.CompletePathAsync("admin", "/admin/users");
        Assert.Equal("admin_required", await QueryAsync(complete));
        await using var db = await host.Base.OpenDbAsync();
        Assert.Equal(0, await db.Users.CountAsync());
    }

    private static async Task LoginLocalOwnerAsync(GoogleHost host)
    {
        await host.StartAsync();
        await SeedUserAsync(host.Base, "owner@example.test", "Local Owner");
        using var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "owner@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Recent_local_password_login_links_google_to_existing_owner()
    {
        await using var host = new GoogleHost();
        await LoginLocalOwnerAsync(host);
        using var initial = await host.SendAsync(HttpMethod.Get, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var state = await JsonAsync(initial);
        Assert.True(IsJsonTrue(state["hasPassword"]));
        Assert.Equal(JsonValueKind.False, ((JsonElement)state["linked"]!).ValueKind);
        await using (var before = await host.Base.OpenDbAsync())
            Assert.False(await before.ExternalLogins.AnyAsync());

        using var linkStart = await host.SendAsync(HttpMethod.Post, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.OK, linkStart.StatusCode);
        var startUrl = (await JsonAsync(linkStart))["startUrl"]!.ToString()!;
        host.Provider.Resolve = _ => ("link-sub-owner", "owner@example.test", true, "Local Owner");
        using var complete = await host.RunOAuthAsync(startUrl);
        Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
        Assert.Equal("/auth/complete?linked=ok", new Uri(SiteOrigin + complete.Headers.Location!.OriginalString).PathAndQuery);

        using var status = await host.SendAsync(HttpMethod.Get, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        var statusJson = await JsonAsync(status);
        Assert.True(IsJsonTrue(statusJson["linked"]));
        Assert.True(IsJsonTrue(statusJson["hasPassword"]));
        Assert.True(IsJsonTrue(statusJson["canUnlink"]));
        await using var db = await host.Base.OpenDbAsync();
        var link = await db.ExternalLogins.SingleAsync();
        Assert.Equal((await db.Users.SingleAsync()).Id, link.UserId);
        Assert.Equal("Google", link.Provider);
        Assert.Equal("link-sub-owner", link.Subject);
    }

    [Fact]
    public async Task Owner_with_local_password_can_unlink_existing_google_login()
    {
        await using var host = new GoogleHost();
        await LoginLocalOwnerAsync(host);
        await using (var before = await host.Base.OpenDbAsync())
        {
            var owner = await before.Users.SingleAsync();
            Assert.NotNull(owner.PasswordHash);
            before.ExternalLogins.Add(new WebBlog.Api.Modules.Identity.Models.ExternalLogin
            {
                UserId = owner.Id, Provider = "Google", Subject = "unlink-owner", CreatedAt = owner.CreatedAt
            });
            await before.SaveChangesAsync();
        }
        using var unlink = await host.SendAsync(HttpMethod.Delete, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.NoContent, unlink.StatusCode);
        using var profile = await host.SendAsync(HttpMethod.Get, "/api/me/profile", null);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        var current = await JsonAsync(profile);
        Assert.Equal("owner@example.test", current["email"]?.ToString());
        Assert.True(IsJsonTrue(current["hasPassword"]));
        using var status = await host.SendAsync(HttpMethod.Get, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        var state = await JsonAsync(status);
        Assert.True(IsJsonTrue(state["hasPassword"]));
        Assert.Equal(JsonValueKind.False, ((JsonElement)state["linked"]!).ValueKind);
        Assert.Equal(JsonValueKind.False, ((JsonElement)state["canUnlink"]!).ValueKind);
        await using var db = await host.Base.OpenDbAsync();
        Assert.Equal(0, await db.ExternalLogins.CountAsync());
        Assert.NotNull((await db.Users.SingleAsync()).PasswordHash);
    }

    [Fact]
    public async Task Passwordless_account_cannot_unlink_last_method_and_can_setup_password_after_reauth()
    {
        await using var host = await new GoogleHost().StartAsync();
        await host.SignInAsync();
        var me = await (await host.SendAsync(HttpMethod.Get, "/api/auth/me", null))
            .Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.False(me!.HasPassword);

        var status = await JsonAsync(await host.SendAsync(HttpMethod.Get, "/api/me/google/link", null));
        Assert.False(IsJsonTrue(status["canUnlink"]));
        var unlink = await host.SendAsync(HttpMethod.Delete, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.Conflict, unlink.StatusCode);
        Assert.Equal("last_login_method", (await JsonAsync(unlink))["code"]?.ToString());

        using var setupStart = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup-start", null);
        Assert.Equal(HttpStatusCode.OK, setupStart.StatusCode);
        var startUrl = (await JsonAsync(setupStart))["startUrl"]!.ToString()!;
        using var redirect = await host.Client.GetAsync(startUrl, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);

        // Provider trả đúng subject đã liên kết → callback cấp proof một lần cho phiên hiện tại.
        host.Provider.Resolve = _ => ("google-sub-1", "google@example.test", true, "Bình Google");
        using var complete = await host.RunOAuthAsync(startUrl);
        Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
        var location = new Uri(SiteOrigin + complete.Headers.Location!.OriginalString).PathAndQuery;
        Assert.Equal("/account?setup=1", location);
        var cookies = string.Join(";", host.Cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>().Select(c => $"{c.Name}={c.Value}"));
        Assert.Contains("WebBlog.Proof=", cookies);

        // Không có proof trong request: server lưu proof trong session gắn user/session/subject/purpose.
        var setPassword = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup",
            new { newPassword = "My new strong passphrase 2026!" });
        Assert.Equal(HttpStatusCode.NoContent, setPassword.StatusCode);

        await using var db = await host.Base.OpenDbAsync();
        var user = await db.Users.SingleAsync(u => u.Id == me.Id);
        Assert.NotNull(user.PasswordHash);
        Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == me.Id));
    }

}
