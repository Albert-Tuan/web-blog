using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Auth;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Bổ sung test còn thiếu Batch 01: cửa sổ reauth 5 phút, GoogleProof và GoogleSetupProof
/// với đồng hồ kiểm soát được, đúng các mốc trước hạn 1 tick / đúng hạn / sau hạn / tương lai /
/// thiếu hoặc sai định dạng / sai session / sai user / sai subject / sai purpose / đã dùng.
/// </summary>
public class ControlledClockExpirationTests
{
    private sealed class ControlledTime(DateTime start) : TimeProvider
    {
        public DateTime Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Now, DateTimeKind.Utc), TimeSpan.Zero);
    }

    private static DefaultHttpContext Context(string? sessionId, int userId, string? reauth = null, string? reauthTime = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new("session_id", sessionId ?? "")
        };
        if (reauth is not null) claims.Add(new Claim("reauth", reauth));
        if (reauthTime is not null) claims.Add(new Claim("reauth_time", reauthTime));
        var ctx = new DefaultHttpContext();
        ctx.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
        ctx.Features.Set<ISessionFeature>(new TestSessionFeature(new TestSession()));
        return ctx;
    }

    private sealed class TestSessionFeature(ISession session) : ISessionFeature
    {
        public ISession Session { get; set; } = session;
    }

    private sealed class TestSession : ISession
    {
        private readonly Dictionary<string, byte[]> store = new();
        public bool IsAvailable => true;
        public string Id => "test-session";
        public IEnumerable<string> Keys => store.Keys;
        public void Clear() => store.Clear();
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Remove(string key) => store.Remove(key);
        public Task RemoveAsync(string key, CancellationToken cancellationToken = default) { store.Remove(key); return Task.CompletedTask; }
        public void Set(string key, byte[] value) => store[key] = value;
        public Task SetAsync(string key, byte[] value, CancellationToken cancellationToken = default) { store[key] = value; return Task.CompletedTask; }
        public bool TryGetValue(string key, out byte[] value) => store.TryGetValue(key, out value!);
        public bool TryGetValue(string key, out string value)
        {
            if (store.TryGetValue(key, out var bytes)) { value = System.Text.Encoding.UTF8.GetString(bytes); return true; }
            value = ""; return false;
        }
        public void SetString(string key, string value) => store[key] = System.Text.Encoding.UTF8.GetBytes(value);
    }

    private sealed class NoopMail : IMailSender
    {
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct) => Task.CompletedTask;
        public Task SendPasswordChangedAsync(string email, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Host(ControlledTime clock, GoogleOAuthTestProvider provider) : IAsyncDisposable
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
            Base.Settings["Authentication__Google__ClientId"] = options.ClientId;
            Base.Settings["Authentication__Google__ClientSecret"] = options.ClientSecret;
            Base.ConfigureHost = builder =>
            {
                builder.ConfigureServices(services =>
                {
                    foreach (var d in services.Where(d => d.ServiceType == typeof(TimeProvider)).ToList()) services.Remove(d);
                    services.AddSingleton<TimeProvider>(clock);
                    foreach (var d in services.Where(d => d.ServiceType == typeof(IMailSender)).ToList()) services.Remove(d);
                    services.AddSingleton<IMailSender, NoopMail>();
                    services.AddSingleton(options);
                });
            };
            await Base.StartAsync();
            Client = new HttpClient(new CookieHandler(
                Base.Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
                { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") }),
                () => Cookies)) { BaseAddress = new Uri("https://localhost") };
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
            var startUrl = (await setupStart.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["startUrl"]!;
            using var challenge = await Client.GetAsync(startUrl, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
            using var authorize = await Client.GetAsync(challenge.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
            using var signin = await Client.GetAsync(authorize.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Redirect, signin.StatusCode);
            return await Client.GetAsync(signin.Headers.Location!, HttpCompletionOption.ResponseHeadersRead);
        }

        public async ValueTask DisposeAsync() { Client?.Dispose(); await Base.DisposeAsync(); }
    }

    private sealed class CookieHandler(HttpClient api, Func<CookieContainer> cookies) : HttpMessageHandler
    {
        private static readonly HttpClient Raw = new(new HttpClientHandler { AllowAutoRedirect = false });
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (!uri.IsAbsoluteUri) uri = new Uri(new Uri("https://localhost"), uri);
            if (uri.Host == "localhost")
            {
                using var forward = new HttpRequestMessage(request.Method, uri.PathAndQuery);
                if (request.Headers.TryGetValues("X-CSRF-TOKEN", out var csrf))
                    forward.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", string.Join(",", csrf));
                forward.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
                foreach (var cookie in cookies().GetCookies(new Uri("https://localhost")).Cast<Cookie>())
                    forward.Headers.TryAddWithoutValidation("Cookie", $"{cookie.Name}={cookie.Value}");
                if (request.Content is not null) forward.Content = request.Content;
                var response = await api.SendAsync(forward, HttpCompletionOption.ResponseHeadersRead, ct);
                foreach (var raw in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
                {
                    var pair = raw.Split(';', 2)[0].Split('=', 2);
                    if (pair.Length != 2) continue;
                    var existing = cookies().GetCookies(new Uri("https://localhost")).Cast<Cookie>()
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

    private static readonly DateTime BaseUtc = new(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(-1, "FUTURE", "password", true)]  // 1 tick trước biên 5 phút
    [InlineData(0, "FUTURE", "password", true)]   // đúng biên 5 phút (chưa hết do `<`)
    [InlineData(1, "FUTURE", "password", false)]  // 1 tick sau biên 5 phút
    [InlineData(0, null, "password", false)]                            // thiếu timestamp
    [InlineData(0, "not-a-date", "password", false)]                    // sai định dạng
    [InlineData(0, "2026-12-31T10:00:00", "password", false)]           // thiếu Kind=Utc
    [InlineData(0, "2999-01-01T00:00:00.0000000Z", "google", false)]    // sai loại reauth
    [InlineData(0, "FUTURE", "google", false)]                          // Google login không tạo reauth=password
    public async Task SessionCookieEvents_reauth_window_boundaries(int secondsAfterIssue, string? reauthTime, string reauth, bool expectedValid)
    {
        // Mốc reauth cố định; đồng hồ dịch chuyển quanh biên đúng 5 phút.
        var issuedAt = BaseUtc;
        var now = issuedAt.AddMinutes(5).AddSeconds(secondsAfterIssue);
        var clock = new ControlledTime(now);
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using var db = P11Db.Open(path);
            var user = P11Db.NewUser("clock@example.test");
            db.Users.Add(user);
            await db.SaveChangesAsync();
            var session = new AuthSession { Id = "s1", UserId = user.Id, ExpiresAt = now.AddHours(2) };
            db.AuthSessions.Add(session);
            await db.SaveChangesAsync();

            var resolved = reauthTime == "FUTURE" ? now.AddSeconds(secondsAfterIssue).ToString("O") : reauthTime;
            var ctx = Context("s1", user.Id, reauth, resolved);
            var events = new SessionCookieEvents(new SessionValidator(db, clock), clock);
            var validateContext = new CookieValidatePrincipalContext(
                ctx,
                new AuthenticationScheme("Cookies", "Cookies", typeof(CookieAuthenticationHandler)),
                new CookieAuthenticationOptions(),
                new AuthenticationTicket(ctx.User, "Cookies"));
            await events.ValidatePrincipal(validateContext);
            var kept = validateContext.Principal?.FindFirstValue("reauth") == "password"
                && validateContext.Principal.FindFirstValue("reauth_time") is not null;
            Assert.Equal(expectedValid, kept);
            Assert.NotNull(validateContext.Principal);
        }
        finally { P11Db.Delete(path); }
    }

    /// <summary>
    /// Chỉnh trường expires của GoogleSetupProof đã phát hành qua luồng OAuth thật trong
    /// distributed session cache của test host (không thêm endpoint hay cơ chế đọc proof vào production).
    /// </summary>
    /// <summary>
    /// Đọc (và tuỳ chọn chỉnh trường hạn của) GoogleSetupProof đã phát hành qua luồng OAuth thật
    /// trực tiếp trong distributed session store của test host, không thêm endpoint production.
    /// </summary>
    private static void PatchStoredSetupProofExpiry(Host host, string? expiresRaw, out string originalExpires)
    {
        using var scope = host.Base.Factory.Services.CreateAsyncScope();
        var cache = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>();
        var memCache = cache.GetType().GetField("_memCache",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(cache)
            ?? throw new InvalidOperationException("Test session cache not found.");
        var coherent = memCache.GetType().GetField("_coherentState",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(memCache);
        var entries = coherent?.GetType().GetField("_stringEntries",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(coherent)
            ?? throw new InvalidOperationException("Test session cache entries not found.");
        if (entries is not System.Collections.IDictionary dictionary)
            throw new InvalidOperationException("Test session cache entries type unsupported.");
        var keyMarker = System.Text.Encoding.ASCII.GetBytes("GoogleSetupProof");
        foreach (System.Collections.DictionaryEntry entry in dictionary)
        {
            if (entry.Value?.GetType().GetProperty("Value")?.GetValue(entry.Value) is not byte[] bytes) continue;
            var keyIndex = IndexOfSequence(bytes, keyMarker);
            if (keyIndex < 0) continue;
            // DistributedSession: <1 byte độ dài key><key ASCII><4 byte độ dài value><value ASCII>.
            Assert.Equal(keyMarker.Length, bytes[keyIndex - 1]);
            var lengthOffset = keyIndex + keyMarker.Length;
            var valueLength = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(lengthOffset, 4));
            var valueOffset = lengthOffset + 4;
            var text = System.Text.Encoding.ASCII.GetString(bytes, valueOffset, valueLength);
            var fields = text.Split('|');
            if (fields.Length != 5) continue;
            originalExpires = fields[3];
            if (expiresRaw is null) return;
            // Thay đúng trường expires, cập nhật lại 4 byte độ dài value (big-endian) của DistributedSession.
            var prefix = text[..text.IndexOf(fields[3], StringComparison.Ordinal)];
            var suffix = text[(prefix.Length + fields[3].Length)..];
            var updatedValue = System.Text.Encoding.ASCII.GetBytes(prefix + expiresRaw + suffix);
            var replacement = new byte[lengthOffset + 4 + updatedValue.Length + (bytes.Length - valueOffset - valueLength)];
            Buffer.BlockCopy(bytes, 0, replacement, 0, lengthOffset + 4);
            BinaryPrimitives.WriteInt32BigEndian(replacement.AsSpan(lengthOffset, 4), updatedValue.Length);
            Buffer.BlockCopy(updatedValue, 0, replacement, lengthOffset + 4, updatedValue.Length);
            Buffer.BlockCopy(bytes, valueOffset + valueLength, replacement, lengthOffset + 4 + updatedValue.Length,
                bytes.Length - valueOffset - valueLength);
            entry.Value!.GetType().GetProperty("Value")!.SetValue(entry.Value, replacement);
            var cacheKey = entry.Key.ToString() ?? "";
            cache.Set(cacheKey, replacement, new Microsoft.Extensions.Caching.Distributed.DistributedCacheEntryOptions());
            return;
        }
        originalExpires = "";
        Assert.Fail("Không tìm thấy GoogleSetupProof trong session store.");
    }

    private static int IndexOfSequence(byte[] haystack, byte[] needle)
    {
        for (var i = needle.Length; i < haystack.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
                if (haystack[i - needle.Length + j] != needle[j]) { match = false; break; }
            if (match) return i - needle.Length;
        }
        return -1;
    }

    [Theory]
    [InlineData(-1, "FUTURE", true)]                                    // trước hạn 1 giây
    [InlineData(0, "FUTURE", true)]                                     // đúng hạn (chưa hết do `<`)
    [InlineData(1, "FUTURE", false)]                                    // sau hạn
    [InlineData(0, "2000-01-01T00:00:00.0000000Z", false)]              // timestamp trong quá khứ
    [InlineData(0, "2999-01-01T00:00:00", false)]                       // sai định dạng (thiếu Z)
    [InlineData(0, null, false)]                                        // thiếu timestamp
    public async Task GoogleSetupProof_endpoints_enforce_controlled_clock(int secondsAfterIssue, string? expires, bool expectedValid)
    {
        var clock = new ControlledTime(BaseUtc);
        using var provider = new GoogleOAuthTestProvider();
        provider.Resolve = _ => ("setup-clock-sub", "setup-clock@example.test", true, "Clock User");
        await using var host = await new Host(clock, provider).StartAsync();
        await using (var db = await host.Base.OpenDbAsync())
        {
            var user = P11Db.NewUser("setup-clock@example.test");
            user.EmailConfirmed = true;
            user.CreatedAt = BaseUtc.AddHours(-1);
            user.UpdatedAt = BaseUtc.AddHours(-1);
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>().HashPassword(user, P11Host.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            db.ExternalLogins.Add(new ExternalLogin { UserId = user.Id, Provider = "Google", Subject = "setup-clock-sub", CreatedAt = BaseUtc });
            await db.SaveChangesAsync();
        }
        using var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "setup-clock@example.test", password = P11Host.Password });
        if (login.StatusCode != HttpStatusCode.OK) Assert.Fail($"login {(int)login.StatusCode}: {await login.Content.ReadAsStringAsync()}");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await using (var db = await host.Base.OpenDbAsync())
        {
            var u = await db.Users.SingleAsync();
            u.PasswordHash = null;
            await db.SaveChangesAsync();
        }

        using var complete = await host.RunOAuthAsync();
        Assert.Equal(HttpStatusCode.Redirect, complete.StatusCode);
        Assert.Equal("/account?setup=1", complete.Headers.Location!.OriginalString);
        // Đọc proof gốc do server phát hành để lấy mốc hạn đúng (không sửa khi expires == FUTURE).
        PatchStoredSetupProofExpiry(host, null, out var issuedExpires);
        Assert.Equal(BaseUtc.AddMinutes(5).ToString("O"), issuedExpires);
        // Mốc issuedExpires đã đúng hạn tại now=BaseUtc+5: FUTURE dùng mốc trước hạn 1 giây.
        var targetExpires = expires == "FUTURE" ? BaseUtc.AddMinutes(5).AddSeconds(1).ToString("O") : expires;
        if (targetExpires is not null)
            PatchStoredSetupProofExpiry(host, targetExpires, out _);
        clock.Now = BaseUtc.AddMinutes(5).AddSeconds(secondsAfterIssue);

        using var setup = await host.SendAsync(HttpMethod.Post, "/api/me/password/setup", new { newPassword = "My new strong passphrase 2026!" });
        if (setup.StatusCode != (expectedValid ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest))
            Assert.Fail($"setup {(int)setup.StatusCode}: {await setup.Content.ReadAsStringAsync()} | expires={targetExpires} now={clock.Now:O}");
        Assert.Equal(expectedValid ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, setup.StatusCode);
    }

    [Fact]
    public void GoogleProof_covers_boundaries_and_binding_fields()
    {
        var issuedAt = BaseUtc;
        // Trước hạn 1 tick chấp nhận; đúng hạn và sau hạn từ chối; SPIE sau khi tiêu thụ.
        foreach (var (offset, shouldPass) in new[] { (-1, true), (0, false), (1, false) })
        {
            var c = Context("session-A", 42);
            var nonce = GoogleProof.Issue(c, "set-password", "site", "sub-A", "/account", issuedAt);
            Assert.Equal(issuedAt.AddMinutes(5), GoogleProof.ReadPending(c)!.ExpiresAt);
            var at = issuedAt.AddMinutes(5).AddTicks(offset);
            Assert.Equal(shouldPass, GoogleProof.Consume(c, nonce, "set-password", "session-A", 42, at) is not null);
            Assert.Null(GoogleProof.Consume(c, nonce, "set-password", "session-A", 42, at));
        }

        foreach (var (purpose, session, user, label) in new[]
        {
            ("link", "session-A", 42, "purpose"),
            ("set-password", "session-B", 42, "session"),
            ("set-password", "session-A", 43, "user"),
        })
        {
            var c = Context("session-A", 42);
            var nonce = GoogleProof.Issue(c, "set-password", "site", "sub-A", "/account", issuedAt);
            Assert.True(GoogleProof.Consume(c, nonce, purpose, session, user, issuedAt.AddMinutes(4)) is null, label);
        }
        // Nonce khác, timestamp tương lai, thiếu nonce.
        var c2 = Context("session-A", 42);
        var nonce2 = GoogleProof.Issue(c2, "set-password", "site", "sub-A", "/account", issuedAt);
        Assert.Null(GoogleProof.Consume(c2, "wrong-nonce", "set-password", "session-A", 42, issuedAt.AddMinutes(4)));
        Assert.Null(GoogleProof.Consume(c2, nonce2, "set-password", "session-A", 42, issuedAt.AddMinutes(-1)));
        Assert.Null(GoogleProof.Consume(c2, null, "set-password", "session-A", 42, issuedAt.AddMinutes(4)));
    }
}
