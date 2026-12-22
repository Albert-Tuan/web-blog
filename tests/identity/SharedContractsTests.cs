using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using WebBlog.Api.Shared;

namespace Module.Tests;

public sealed class SharedContractsTests(IdentityHost host) : IClassFixture<IdentityHost>
{
    private readonly IdentityHost host = host.CreateSchema();
    private const string Password = "My long test passphrase 2026!";

    [Fact]
    public void SearchKey_normalizes_nfc_trims_and_uppercases_invariant()
    {
        // Quy ước: NFC → Trim → ToUpperInvariant → NFC.
        Assert.Equal("ĐĂNG NHẬP", SearchKey.From("  đăng nhập  "));

        // NFC và NFD tương đương (ế dựng sẵn so với e + dấu mũ + dấu sắc).
        Assert.Equal(SearchKey.From("ế"), SearchKey.From("e\u0302\u0301"));
        Assert.Equal(SearchKey.From("Ế"), SearchKey.From("ế"));

        // Tiếng Việt có dấu, hoa thường, khoảng trắng, rỗng.
        Assert.Equal(SearchKey.From("tiếng Việt"), SearchKey.From("  TIẾNG VIỆT "));
        Assert.Equal("TIẾNG VIỆT", SearchKey.From("  tiếng Việt  "));
        Assert.Equal("", SearchKey.From(""));
        Assert.Equal("", SearchKey.From("   "));

        // Idempotence.
        var once = SearchKey.From("  Đặng Thị Hòa  ");
        Assert.Equal(once, SearchKey.From(once));

        // Kết quả luôn ở dạng NFC.
        Assert.Equal(once, once.Normalize(System.Text.NormalizationForm.FormC));
        Assert.Equal(once.Length, once.Normalize(System.Text.NormalizationForm.FormC).Length);
    }

    [Fact]
    public void PageResult_carries_paging_metadata()
    {
        var page = new PageResult<string>(["a", "b"], 1, 2, 5, 3);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(3, page.TotalPages);
    }

    [Fact]
    public async Task Guest_can_read_the_legacy_post_list()
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var response = await client.GetAsync("/api/posts");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"id\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Csrf_endpoint_returns_a_token()
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var response = await client.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.False(string.IsNullOrEmpty(body?["token"]));
    }

    [Fact]
    public async Task Register_then_me_then_logout_keeps_the_existing_round_trip()
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        string suffix = Guid.NewGuid().ToString("N");

        async Task<HttpRequestMessage> WithAsync(string method, string path, object? body)
        {
            // Token phải lấy lại sau mỗi lần đổi danh tính: antiforgery gắn với phiên hiện tại.
            var token = (await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf"))!["token"];
            var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(body) };
            request.Headers.Add("X-CSRF-TOKEN", token);
            return request;
        }

        var register = await client.SendAsync(await WithAsync("POST", "/api/auth/register", new { email = $"an-{suffix}@example.test", password = Password }));
        Assert.Equal(HttpStatusCode.Created, register.StatusCode); // P0 giữ hành vi 201 kèm phiên.

        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var logout = await client.SendAsync(await WithAsync("POST", "/api/auth/logout", null));
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Write_without_csrf_is_rejected()
    {
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email = "no-csrf@example.test", password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
