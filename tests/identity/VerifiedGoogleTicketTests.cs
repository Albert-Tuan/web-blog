using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Regression cho lỗi callback Google thật: ResolveIdentity từng chỉ chấp nhận danh tính
/// trong environment Testing, làm Development/Production luôn trả invalid_state dù ticket
/// đã được ASP.NET Core xác minh qua TemporaryCookieScheme.
///
/// Host test dùng IAuthenticationHandler xác minh coupon do chính luồng challenge phát ra
/// (xác minh state/correlation do handler/controller ký), độc lập với credential Google thật,
/// không thêm endpoint test vào production và không đổi environment sang Testing.
/// </summary>
public class VerifiedGoogleTicketTests
{
    private const string SiteOrigin = "https://localhost";

    private sealed class NoopMail : IMailSender
    {
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct) => Task.CompletedTask;
        public Task SendPasswordChangedAsync(string email, CancellationToken ct) => Task.CompletedTask;
    }

    /// <summary>
    /// Đại diện cho handler OAuth đã xác minh state/correlation/code exchange/userinfo:
    /// ChallengeAsync phát coupon gắn đúng purpose/audience/nonce do controller ký;
    /// AuthenticateAsync chỉ trả AuthenticateResult.Success khi coupon và nonce khớp.
    /// </summary>
    private sealed class VerifiedGoogleHandler : IAuthenticationHandler
    {
        public const string CookieName = "Test.VerifiedGoogleTicket";
        private AuthenticationScheme scheme = null!;
        private HttpContext context = null!;
        private readonly TicketStore store;

        public VerifiedGoogleHandler(TicketStore store) => this.store = store;

        public Task InitializeAsync(AuthenticationScheme scheme, HttpContext context)
        {
            this.scheme = scheme;
            this.context = context;
            return Task.CompletedTask;
        }

        public Task<AuthenticateResult> AuthenticateAsync()
        {
            if (!context.Request.Cookies.TryGetValue(CookieName, out var ticket)
                || !store.TryRead(ticket, context.Request.Query["nonce"], out var claims, out var items))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity(claims, scheme.Name);
            var properties = new AuthenticationProperties();
            // Chỉ giữ state/correlation do controller ký; không đưa subject/email/verified vào properties.
            foreach (var pair in items) properties.Items[pair.Key] = pair.Value;
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), properties, scheme.Name)));
        }

        public async Task ChallengeAsync(AuthenticationProperties? properties)
        {
            if (store.FailChallenge)
            {
                context.Response.Redirect(QueryHelpers.AddQueryString("/api/auth/google/complete",
                    new Dictionary<string, string?> { ["error"] = "access_denied" }));
                return;
            }
            if (store.ProviderFailure)
            {
                context.Response.Redirect(QueryHelpers.AddQueryString("/api/auth/google/complete",
                    new Dictionary<string, string?> { ["error"] = "provider_error" }));
                return;
            }
            var items = properties?.Items ?? new Dictionary<string, string?>();
            items.TryGetValue(GoogleProofEvents.NonceKey, out var nonceRaw); var nonce = nonceRaw ?? "";
            var (subject, email, verified, name) = store.NextIdentity();
            var ticket = store.Issue(nonce, subject, email, verified, name, items);
            context.Response.Cookies.Append(CookieName, ticket, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/"
            });
            // Ghi cookie tạm WebBlog.External đúng như GoogleProofEvents.TicketReceived trên develop:
            // danh tính đã xác minh nằm trong AuthenticationProperties của ticket tạm.
            var claims = new List<Claim>();
            var authProps = new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10) };
            authProps.Items["provider"] = "Google";
            authProps.Items["subject"] = subject;
            authProps.Items["email"] = email;
            authProps.Items["emailVerified"] = store.OmitVerifiedClaim ? "" : store.VerifiedClaimValue;
            authProps.Items["name"] = name;
            foreach (var pair in items) authProps.Items[pair.Key] = pair.Value;
            if (!store.OmitTemporaryCookie && !store.CorruptTicket)
                await context.SignInAsync(IdentityModule.TemporaryCookieScheme,
                    new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityModule.TemporaryCookieScheme)), authProps);

            // Giống GoogleProofEvents.TicketReceived: ghi cookie tạm rồi chuyển về Complete,
            // chỉ truyền provider/nonce/purpose/audience/returnUrl qua query (không truyền danh tính).
            var complete = new Dictionary<string, string?>
            {
                ["provider"] = "Google",
                ["nonce"] = nonce,
                ["purpose"] = items.TryGetValue(GoogleProofEvents.PurposeKey, out var purposeRaw) ? purposeRaw : null,
                ["audience"] = items.TryGetValue(GoogleProofEvents.AudienceKey, out var audienceRaw) ? audienceRaw : null,
                ["returnUrl"] = items.TryGetValue(GoogleProofEvents.ReturnUrlKey, out var returnRaw) ? returnRaw : null,
            };
            context.Response.Redirect(QueryHelpers.AddQueryString("/api/auth/google/complete", complete));
        }

        public Task ForbidAsync(AuthenticationProperties? properties) => Task.CompletedTask;
    }

    /// <summary>Coupon tồn tại trong bộ nhớ test, không chứa credential hay token thật.</summary>
    private sealed class TicketStore
    {
        private readonly Dictionary<string, TicketClaims> tickets = new(StringComparer.Ordinal);
        private int counter;
        public bool? EmailVerifiedOverride { get; set; }
        public bool CorruptTicket { get; set; }
        public bool OmitVerifiedClaim { get; set; }
        public string VerifiedClaimValue { get; set; } = "true";
        public bool OmitTicket { get; set; }
        public bool OmitTemporaryCookie { get; set; }
        public bool FailChallenge { get; set; }
        public bool ProviderFailure { get; set; }
        public bool TamperQueryIdentity { get; set; }

        private (string Subject, string Email, bool Verified, string Name) currentIdentity = ("verified-sub-1", "verified-1@example.test", true, "Người dùng 1");
        public bool RepeatIdentity { get; set; }
        public void SetIdentity(string subject, string email, bool verified, string name) =>
            currentIdentity = (subject, email, verified, name);

        public (string Subject, string Email, bool Verified, string Name) NextIdentity()
        {
            if (RepeatIdentity) return (currentIdentity.Subject, currentIdentity.Email, EmailVerifiedOverride ?? currentIdentity.Verified, currentIdentity.Name);
            var n = Interlocked.Increment(ref counter);
            currentIdentity = ($"verified-sub-{n}", $"verified-{n}@example.test", EmailVerifiedOverride ?? true, $"Người dùng {n}");
            return currentIdentity;
        }

        public string Issue(string nonce, string subject, string email, bool verified, string name,
            IDictionary<string, string?> items)
        {
            var key = Guid.NewGuid().ToString("N");
            tickets[key] = new TicketClaims(subject, email, verified, name, new Dictionary<string, string?>(items) { [GoogleProofEvents.NonceKey] = nonce });
            return key;
        }

        public bool TryRead(string key, string? nonce, out List<Claim> claims, out IDictionary<string, string?> items)
        {
            claims = [];
            items = new Dictionary<string, string?>();
            if (OmitTicket || !tickets.TryGetValue(key, out var ticket)) return false;
            if (!ticket.Items.TryGetValue(GoogleProofEvents.NonceKey, out var issued)
                || string.IsNullOrEmpty(nonce) || issued != nonce) return false;
            claims.Add(new Claim(ClaimTypes.NameIdentifier, ticket.Subject));
            claims.Add(new Claim(ClaimTypes.Email, ticket.Email));
            if (!OmitVerifiedClaim) claims.Add(new Claim("email_verified", VerifiedClaimValue));
            claims.Add(new Claim(ClaimTypes.Name, ticket.Name));
            items = ticket.Items;
            return true;
        }

        private sealed record TicketClaims(string Subject, string Email, bool Verified, string Name,
            Dictionary<string, string?> Items);
    }

    private sealed class TicketHost : IAsyncDisposable
    {
        private readonly string environment;
        private readonly string database = Path.Combine(Path.GetTempPath(), $"verified-google-{Guid.NewGuid():N}.db");
        public TicketStore Store { get; } = new();
        public HttpClient Client { get; private set; } = null!;
        public CookieContainer Cookies { get; } = new();
        public WebApplicationFactory<Program> App { get; private set; } = null!;
        public string DatabasePath => database;

        public TicketHost(string environment, bool? emailVerifiedOverride = null)
        {
            this.environment = environment;
            Store.EmailVerifiedOverride = emailVerifiedOverride;
        }

        public async Task<TicketHost> StartAsync()
        {
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.UseContentRoot(IdentityHost.ApiContentRoot);
                builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
                builder.UseSetting("IdentityMail:PublicOrigin", SiteOrigin);
                builder.UseSetting("GoogleAuth:SiteOrigin", SiteOrigin);
                builder.UseSetting("Authentication:Google:ClientId", "verified-ticket-client-id");
                builder.UseSetting("Authentication:Google:ClientSecret", "verified-ticket-client-secret");
                builder.ConfigureServices(services =>
                {
                    services.Remove(services.Single(d => d.ServiceType == typeof(IMailSender)));
                    services.AddSingleton<IMailSender, NoopMail>();
                    services.AddSingleton(Store);
                    // Thay handler Google trong test host bằng coupon đã xác minh; không đụng production code.
                    services.AddSingleton<VerifiedGoogleHandler>();
                    var inner = services.Last(d => d.ServiceType == typeof(IAuthenticationHandlerProvider));
                    services.Remove(inner);
                    services.Add(new ServiceDescriptor(typeof(IAuthenticationHandlerProvider), sp =>
                        new TestHandlerProvider(new AuthenticationHandlerProvider(sp.GetRequiredService<IAuthenticationSchemeProvider>()), sp),
                        inner.Lifetime));
                });
            });
            await using (var scope = factory.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync();

            App = factory;
            Client = new HttpClient(new CookieBridge(
                factory.CreateClient(new WebApplicationFactoryClientOptions
                { AllowAutoRedirect = false, BaseAddress = new Uri(SiteOrigin) }), Cookies))
            { BaseAddress = new Uri(SiteOrigin) };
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

        /// <summary>Chạy luồng challenge có proof (link/set-password) → coupon verified → /api/auth/google/complete.</summary>
        public async Task<HttpResponseMessage> RunProofOAuthAsync(string startUrl)
        {
            using var challenge = await Client.GetAsync(startUrl, HttpCompletionOption.ResponseHeadersRead);
            if (challenge.StatusCode != HttpStatusCode.Redirect) throw new Exception($"challenge={challenge.StatusCode} {await challenge.Content.ReadAsStringAsync()}");
            using var callback = await Client.GetAsync(challenge.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
            if (callback.StatusCode != HttpStatusCode.Redirect) throw new Exception($"callback={callback.StatusCode} {await callback.Content.ReadAsStringAsync()}");
            var finalUrl = callback.Headers.Location!;
            using var complete = await Client.GetAsync(finalUrl, HttpCompletionOption.ResponseHeadersRead);
            if (complete.StatusCode == HttpStatusCode.Redirect)
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    RequestMessage = complete.RequestMessage,
                    Headers = { Location = complete.Headers.Location ?? finalUrl }
                };
            if (complete.StatusCode == HttpStatusCode.NotFound)
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    RequestMessage = complete.RequestMessage,
                    Headers = { Location = finalUrl }
                };
            return complete;
        }

        /// <summary>Chạy /api/auth/google/start → coupon verified → /api/auth/google/complete.</summary>
        public async Task<string> SignInPathAsync(string audience = "site", string? returnUrl = null,
            bool runComplete = true, bool tamperQueryIdentity = false)
        {
            var start = $"/api/auth/google/start?audience={audience}"
                + (returnUrl is null ? "" : $"&returnUrl={Uri.EscapeDataString(returnUrl)}");
            using var challenge = await Client.GetAsync(start, HttpCompletionOption.ResponseHeadersRead);
            if (challenge.StatusCode != HttpStatusCode.Redirect) throw new Exception($"challenge={challenge.StatusCode} {await challenge.Content.ReadAsStringAsync()}");
            using var callback = await Client.GetAsync(challenge.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
            if (callback.StatusCode != HttpStatusCode.Redirect) throw new Exception($"callback={callback.StatusCode} {await callback.Content.ReadAsStringAsync()} loc={challenge.Headers.Location}");
            var completeUrl = callback.Headers.Location!;
            if (tamperQueryIdentity)
            {
                var builder = new UriBuilder(completeUrl.IsAbsoluteUri ? completeUrl : new Uri(new Uri(SiteOrigin), completeUrl));
                var query = System.Web.HttpUtility.ParseQueryString(builder.Query);
                query["subject"] = "ATTACKER_SUB_IN_QUERY";
                query["email"] = "attacker@example.test";
                query["emailVerified"] = "true";
                builder.Query = query.ToString()!;
                completeUrl = builder.Uri;
            }
            if (!runComplete) return completeUrl.IsAbsoluteUri ? completeUrl.PathAndQuery : completeUrl.OriginalString;
            using var complete = await Client.GetAsync(completeUrl, HttpCompletionOption.ResponseHeadersRead);
            if (complete.StatusCode != HttpStatusCode.Redirect)
            {
                if (complete.StatusCode == HttpStatusCode.NotFound
                    && (completeUrl.IsAbsoluteUri ? completeUrl.AbsolutePath : new Uri(SiteOrigin + completeUrl).AbsolutePath) == "/auth/complete")
                    return completeUrl.IsAbsoluteUri ? completeUrl.PathAndQuery : completeUrl.OriginalString;
                throw new Exception($"complete={complete.StatusCode} {await complete.Content.ReadAsStringAsync()} loc={completeUrl}");
            }
            return complete.Headers.Location!.IsAbsoluteUri
                ? complete.Headers.Location.PathAndQuery
                : complete.Headers.Location.OriginalString;
        }

        public async ValueTask DisposeAsync()
        {
            Client?.Dispose();
            if (App is not null) await App.DisposeAsync();
            File.Delete(database);
            File.Delete(database + "-wal");
            File.Delete(database + "-shm");
        }
    }

    /// <summary>Chỉ thay handler cho scheme WebBlog.Google; các scheme khác dùng handler gốc đã đăng ký.</summary>
    private sealed class TestHandlerProvider(IAuthenticationHandlerProvider inner, IServiceProvider services)
        : IAuthenticationHandlerProvider
    {
        private readonly Dictionary<string, IAuthenticationHandler> handlers = new(StringComparer.Ordinal);
        public async Task<IAuthenticationHandler?> GetHandlerAsync(HttpContext context, string authenticationScheme)
        {
            if (authenticationScheme != IdentityModule.GoogleScheme)
                return await inner.GetHandlerAsync(context, authenticationScheme);
            if (!handlers.TryGetValue(authenticationScheme, out var handler))
            {
                handler = ActivatorUtilities.CreateInstance<VerifiedGoogleHandler>(services);
                handlers[authenticationScheme] = handler;
            }
            await handler.InitializeAsync(new AuthenticationScheme(authenticationScheme, null, typeof(VerifiedGoogleHandler)), context);
            return handler;
        }
    }

    private sealed class CookieBridge(HttpClient api, CookieContainer cookies) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var forward = new HttpRequestMessage(request.Method, request.RequestUri!.PathAndQuery);
            if (request.Headers.TryGetValues("X-CSRF-TOKEN", out var csrf))
                forward.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", string.Join(",", csrf));
            forward.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            foreach (var cookie in cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>())
                forward.Headers.TryAddWithoutValidation("Cookie", $"{cookie.Name}={cookie.Value}");
            if (request.Content is not null) forward.Content = request.Content;
            var response = await api.SendAsync(forward, HttpCompletionOption.ResponseHeadersRead, ct);

            foreach (var raw in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
            {
                var head = raw.Split(';', 2)[0];
                var pair = head.Split('=', 2);
                if (pair.Length != 2) continue;
                var existing = cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>()
                    .FirstOrDefault(c => c.Name == pair[0]);
                if (raw.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase) || pair[1].Length == 0)
                {
                    if (existing is not null)
                    {
                        existing.Value = "";
                        existing.Expired = true;
                        cookies.SetCookies(new Uri(SiteOrigin), $"{existing.Name}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/");
                    }
                    continue;
                }
                if (existing is not null) { existing.Value = pair[1]; existing.Expired = false; }
                else cookies.Add(new Cookie(pair[0], pair[1], "/", "localhost"));
            }
            return response;
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Verified_google_ticket_signs_in_first_user_in_development_and_production(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        var path = await host.SignInPathAsync();
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + path).AbsolutePath);
        Assert.DoesNotContain("error=", path);
        Assert.Contains("returnUrl=%2Faccount", path);

        var me = await host.SendAsync(HttpMethod.Get, "/api/auth/me", null);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var user = await me.Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.NotNull(user);
        Assert.True(user.EmailConfirmed);
        Assert.False(user.HasPassword);
        Assert.Equal("User", user.Role);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Verified_google_ticket_signs_in_existing_linked_user_without_duplicating(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        host.Store.RepeatIdentity = true;
        await host.SignInPathAsync();
        var first = await (await host.SendAsync(HttpMethod.Get, "/api/auth/me", null))
            .Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        using var logout = await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var leftover = host.Cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>().Where(c => c.Name == "WebBlog.Auth").ToList();
        Assert.Empty(leftover);
        await host.SignInPathAsync();
        var second = await (await host.SendAsync(HttpMethod.Get, "/api/auth/me", null))
            .Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.True(first!.Id == second!.Id, $"first={first.Id} ({first.Email}) second={second!.Id} ({second.Email})");
        await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={host.DatabasePath};Pooling=False").Options);
        var users = await db.Users.Select(u => new { u.Id, u.Email, u.NormalizedEmail, u.RoleId, u.EmailConfirmed }).ToListAsync();
        var external = await db.ExternalLogins.Select(l => new { l.UserId, l.Provider, l.Subject }).ToListAsync();
        Assert.True(users.Count == 1 && external.Count == 1, $"users={users.Count} external={external.Count}");
    }

    private static string ErrorOf(string pathAndQuery) =>
        System.Web.HttpUtility.ParseQueryString(new Uri(SiteOrigin + pathAndQuery).Query)["error"] ?? "";

    private static async Task<BlogDbContext> OpenDbAsync(TicketHost host) =>
        new(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={host.DatabasePath};Pooling=False").Options);

    private static async Task SeedLocalUserAsync(TicketHost host, string email, int roleId = 1)
    {
        await using var db = await OpenDbAsync(host);
        var now = DateTime.UtcNow;
        var user = new WebBlog.Api.Models.AppUser
        {
            Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = "Chủ tài khoản",
            SearchText = AccountNormalization.BuildSearchText("Chủ tài khoản", email),
            RoleId = roleId, IsActive = true, EmailConfirmed = true, DeletedAt = null,
            PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>()
                .HashPassword(new WebBlog.Api.Models.AppUser(), P11Host.Password),
            Version = 1, CreatedAt = now, UpdatedAt = now
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
    }

    private static async Task<HttpResponseMessage> LocalLoginAsync(TicketHost host, string email)
    {
        using var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return login;
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Missing_or_invalid_ticket_is_rejected_in_development_and_production(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        // Không có cookie tạm WebBlog.External: dù query chứa subject/email/emailVerified giả mạo,
        // Complete vẫn từ chối invalid_state và không tạo user.
        host.Store.OmitTemporaryCookie = true;
        var forged = await host.SignInPathAsync(tamperQueryIdentity: true);
        Assert.Equal("invalid_state", ErrorOf(forged));
        await using var db = await OpenDbAsync(host);
        Assert.Equal(0, await db.Users.CountAsync());

        // Ticket hợp lệ nhưng state/nonce bị sửa trên query: cookie tạm vẫn đã xác minh
        // nên không tin query chỉ đổi nonce; kiểm tra nonce khớp với properties đã ký.
        host.Store.OmitTemporaryCookie = false;
        var altered = await host.SignInPathAsync(tamperQueryIdentity: true);
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + altered).AbsolutePath);
        Assert.Equal(1, await db.Users.CountAsync());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Query_supplied_identity_never_bypasses_verified_ticket(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        var path = await host.SignInPathAsync(tamperQueryIdentity: true);
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + path).AbsolutePath);
        Assert.DoesNotContain("error=", path);
        var me = await host.SendAsync(HttpMethod.Get, "/api/auth/me", null);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var user = await me.Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.NotEqual("attacker@example.test", user!.Email);
        Assert.StartsWith("verified-", user.Email);
    }

    [Theory]
    [InlineData("Development", "false")]
    [InlineData("Production", "false")]
    [InlineData("Development", "missing")]
    [InlineData("Production", "missing")]
    public async Task Unverified_google_email_is_rejected_and_creates_nothing(string environment, string mode)
    {
        await using var host = await new TicketHost(environment, emailVerifiedOverride: false).StartAsync();
        if (mode == "missing") host.Store.OmitVerifiedClaim = true;
        else host.Store.VerifiedClaimValue = "false";
        var path = await host.SignInPathAsync();
        Assert.Equal("email_unverified", ErrorOf(path));
        await using var db = await OpenDbAsync(host);
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.ExternalLogins.CountAsync());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Verified_google_claim_accepts_uppercase_True_mapping(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        host.Store.VerifiedClaimValue = "True";
        var path = await host.SignInPathAsync();
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + path).AbsolutePath);
        Assert.DoesNotContain("error=", path);
        var me = await host.SendAsync(HttpMethod.Get, "/api/auth/me", null);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Admin_audience_rejects_non_admin_and_accepts_admin(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        host.Store.RepeatIdentity = true;
        await host.SignInPathAsync(); // tạo user thường đã liên kết Google
        using var logoutInitial = await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logoutInitial.StatusCode);
        Assert.Equal("admin_required", ErrorOf(await host.SignInPathAsync("admin", "/admin/users")));
        await using (var db = await OpenDbAsync(host))
        {
            var user = await db.Users.SingleAsync();
            user.RoleId = WebBlog.Api.Modules.Identity.Models.Role.AdminId;
            await db.SaveChangesAsync();
        }
        using var logout = await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var path = await host.SignInPathAsync("admin", "/admin/users");
        Assert.Equal("/auth/complete", new Uri(SiteOrigin + path).AbsolutePath);
        Assert.Contains("returnUrl=%2Fadmin%2Fusers", path);
        var me = await host.SendAsync(HttpMethod.Get, "/api/auth/me", null);
        var userResponse = await me.Content.ReadFromJsonAsync<WebBlog.Api.Contracts.UserResponse>();
        Assert.Equal("Admin", userResponse!.Role);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Google_linking_and_unlinking_work_with_verified_ticket(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        await SeedLocalUserAsync(host, "owner@example.test");
        await LocalLoginAsync(host, "owner@example.test");
        host.Store.SetIdentity("link-sub-owner", "owner@example.test", true, "Chủ tài khoản");
        host.Store.RepeatIdentity = true;

        using var linkStart = await host.SendAsync(HttpMethod.Post, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.OK, linkStart.StatusCode);
        var startUrl = (await linkStart.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["startUrl"]!;
        using var complete = await host.RunProofOAuthAsync(startUrl);
        Assert.Contains("/auth/complete?linked=ok", complete.Headers.Location!.OriginalString);

        using var status = await host.SendAsync(HttpMethod.Get, "/api/me/google/link", null);
        var state = await status.Content.ReadFromJsonAsync<Dictionary<string, bool>>();
        Assert.True(state!["linked"]);
        Assert.True(state["canUnlink"]);

        using var unlink = await host.SendAsync(HttpMethod.Delete, "/api/me/google/link", null);
        Assert.Equal(HttpStatusCode.NoContent, unlink.StatusCode);
        await using var db = await OpenDbAsync(host);
        Assert.Equal(0, await db.ExternalLogins.CountAsync());
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Google_passwordless_setup_works_with_verified_ticket(string environment)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        host.Store.RepeatIdentity = true;
        await host.SignInPathAsync();
        using var setupStart = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup-start", null);
        Assert.Equal(HttpStatusCode.OK, setupStart.StatusCode);
        var startUrl = (await setupStart.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["startUrl"]!;
        using var complete = await host.RunProofOAuthAsync(startUrl);
        Assert.Contains("/account?setup=1", complete.Headers.Location!.OriginalString);

        using var setup = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup",
            new { newPassword = "My new strong passphrase 2026!" });
        Assert.Equal(HttpStatusCode.NoContent, setup.StatusCode);
        await using var db = await OpenDbAsync(host);
        Assert.NotNull((await db.Users.SingleAsync()).PasswordHash);
        Assert.Equal(0, await db.AuthSessions.CountAsync());
    }

    [Theory]
    [InlineData("Development", "access_denied", "cancelled")]
    [InlineData("Production", "access_denied", "cancelled")]
    [InlineData("Development", "provider_error", "provider_error")]
    [InlineData("Production", "provider_error", "provider_error")]
    [InlineData("Development", "corrupt_ticket", "invalid_state")]
    [InlineData("Production", "corrupt_ticket", "invalid_state")]
    public async Task Callback_failure_and_cancellation_show_public_errors(string environment, string providerError, string expected)
    {
        await using var host = await new TicketHost(environment).StartAsync();
        if (providerError == "access_denied") host.Store.FailChallenge = true;
        else if (providerError == "provider_error") host.Store.ProviderFailure = true;
        else host.Store.CorruptTicket = true;
        var path = await host.SignInPathAsync();
        Assert.Equal(expected, ErrorOf(path));
        await using var db = await OpenDbAsync(host);
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Fact]
    public async Task Testing_fake_provider_remains_isolated_and_passes()
    {
        using var provider = new GoogleOAuthTestProvider();
        var options = new GoogleAuthOptions { ClientId = "test-google-client-id", ClientSecret = "test-google-client-secret" };
        var p11 = new P11Host();
        p11.Settings["GoogleAuth:TestAuthority"] = provider.Authority;
        p11.Settings["GoogleAuth__TestAuthority"] = provider.Authority;
        p11.Settings["IdentityMail:PublicOrigin"] = "https://localhost";
        p11.Settings["Authentication:Google:ClientId"] = options.ClientId;
        p11.Settings["Authentication:Google:ClientSecret"] = options.ClientSecret;
        p11.ConfigureHost = builder => builder.ConfigureServices(services => services.AddSingleton(options));
        await using var host = await p11.StartAsync();
        var cookies = new CookieContainer();
        using var client = new HttpClient(new P5TestCookieShim(
            host.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri(SiteOrigin) }),
            cookies)) { BaseAddress = new Uri(SiteOrigin) };
        using var challenge = await client.GetAsync("/api/auth/google/start?audience=site", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        using var authorize = await client.GetAsync(challenge.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        using var signin = await client.GetAsync(authorize.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, signin.StatusCode);
        // Testing provider không có cookie tạm → vẫn đi qua nhánh Testing cô lập.
        using var complete = await client.GetAsync(signin.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
        var finalLocation = complete.Headers.Location!;
        var final = finalLocation.IsAbsoluteUri ? finalLocation.PathAndQuery : finalLocation.OriginalString;
        Assert.Contains("/auth/complete?returnUrl=%2Faccount", final);
    }

    private sealed class P5TestCookieShim(HttpClient api, CookieContainer cookies) : HttpMessageHandler
    {
        private static readonly HttpClient Raw = new(new HttpClientHandler { AllowAutoRedirect = false });
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "localhost")
            {
                using var forward = new HttpRequestMessage(request.Method, uri.PathAndQuery);
                forward.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
                foreach (var cookie in cookies.GetCookies(new Uri(SiteOrigin)).Cast<Cookie>())
                    forward.Headers.TryAddWithoutValidation("Cookie", $"{cookie.Name}={cookie.Value}");
                var response = await api.SendAsync(forward, HttpCompletionOption.ResponseHeadersRead, ct);
                foreach (var raw in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
                {
                    var pair = raw.Split(';', 2)[0].Split('=', 2);
                    if (pair.Length == 2) cookies.Add(new Cookie(pair[0], pair[1], "/", "localhost"));
                }
                return response;
            }
            return await Raw.SendAsync(new HttpRequestMessage(request.Method, uri), HttpCompletionOption.ResponseHeadersRead, ct);
        }
    }
}
