using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Modules.Services;
using WebBlog.Api.Shared;

namespace Services.Tests;

/// <summary>S1: API liên hệ chạy trên Program thật (cookie, CSRF, policy Admin thật) và SQLite tạm.</summary>
public sealed class ContactsTests : IAsyncLifetime
{
    private const string Password = "Mat-khau-test-123";
    private readonly string database = Path.Combine(Path.GetTempPath(), $"contacts-{Guid.NewGuid():N}.db");
    private WebApplicationFactory<Program> factory = null!;
    private HttpClient guest = null!;

    public async Task InitializeAsync()
    {
        factory = CreateFactory(contactsPerMinute: 1000);
        guest = NewClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        await db.Database.EnsureCreatedAsync();
        var hasher = new PasswordHasher<AppUser>();
        foreach (var (email, role) in new[] { ("admin@example.test", Role.AdminId), ("user@example.test", Role.UserId) })
        {
            var user = new AppUser
            {
                Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = "Tài khoản test",
                SearchText = SearchKey.From(email), RoleId = role, EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            user.UpdatedAt = user.CreatedAt;
            user.PasswordHash = hasher.HashPassword(user, Password);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        guest.Dispose();
        await factory.DisposeAsync();
        File.Delete(database);
    }

    [Fact]
    public async Task Guest_can_send_and_the_contact_is_saved_trimmed_with_search_text()
    {
        var response = await SendAsync(guest, HttpMethod.Post, "/api/contacts",
            Form(name: "  Nguyễn An  ", subject: "Hỏi về React"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("New", body.GetProperty("status").GetString());
        Assert.EndsWith("Z", body.GetProperty("createdAt").GetString());

        await using var db = OpenDb();
        var saved = await db.Set<Contact>().SingleAsync();
        Assert.Equal(body.GetProperty("id").GetInt32(), saved.Id);
        Assert.Equal("Nguyễn An", saved.Name);
        Assert.Equal("NGUYỄN AN KHACH@EXAMPLE.TEST HỎI VỀ REACT NỘI DUNG LIÊN HỆ THỬ", saved.SearchText);
    }

    [Theory]
    [InlineData("name", " A ")]
    [InlineData("name", "😀")] // C# đếm 2, SQLite đếm 1: phải là 400, không được lỗi 500.
    [InlineData("name", "An\0")]
    [InlineData("name", null)]
    [InlineData("email", "khong-phai-email")]
    [InlineData("email", "")]
    [InlineData("subject", "ab")]
    [InlineData("message", "  ngắn    ")]
    public async Task Invalid_form_returns_400_with_the_field_name_and_saves_nothing(string field, string? value)
    {
        var form = Form();
        form[field] = value;
        var response = await SendAsync(guest, HttpMethod.Post, "/api/contacts", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains((await JsonAsync(response)).GetProperty("errors").EnumerateObject(),
            error => error.Name.Equals(field, StringComparison.OrdinalIgnoreCase));
        await using var db = OpenDb();
        Assert.Equal(0, await db.Set<Contact>().CountAsync());
    }

    [Fact]
    public async Task Length_limits_accept_the_maximum_and_reject_one_more()
    {
        var max = Form(name: new string('a', 80), subject: new string('b', 150), message: new string('c', 3000));
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(guest, HttpMethod.Post, "/api/contacts", max)).StatusCode);
        max["message"] = new string('c', 3001);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(guest, HttpMethod.Post, "/api/contacts", max)).StatusCode);
    }

    [Fact]
    public async Task Sending_without_csrf_token_is_rejected()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync("/api/contacts", Form())).StatusCode);
    }

    [Fact]
    public async Task Sending_too_often_returns_429()
    {
        await using var limited = CreateFactory(contactsPerMinute: 2);
        using var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.Created, (await SendAsync(client, HttpMethod.Post, "/api/contacts", Form())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendAsync(client, HttpMethod.Post, "/api/contacts", Form())).StatusCode);
    }

    [Fact]
    public async Task Admin_endpoints_reject_guests_and_normal_users()
    {
        var id = (await SeedAsync(("An Nguyễn", "New", 0)))[0];
        using var user = await LoginAsync("user@example.test");
        foreach (var (client, expected) in new[] { (guest, HttpStatusCode.Unauthorized), (user, HttpStatusCode.Forbidden) })
        {
            Assert.Equal(expected, (await client.GetAsync("/api/admin/contacts")).StatusCode);
            Assert.Equal(expected, (await client.GetAsync($"/api/admin/contacts/{id}")).StatusCode);
            Assert.Equal(expected, (await SetStatusAsync(client, id, "Read", 1)).StatusCode);
        }
    }

    [Fact]
    public async Task List_hides_the_message_and_detail_shows_it()
    {
        var id = (await SeedAsync(("An Nguyễn", "New", 0)))[0];
        using var admin = await LoginAsync("admin@example.test");
        var item = (await ListAsync(admin, "")).GetProperty("items")[0];
        Assert.False(item.TryGetProperty("message", out _));
        Assert.False(item.TryGetProperty("searchText", out _));
        var detail = await JsonAsync(await admin.GetAsync($"/api/admin/contacts/{id}"));
        Assert.Equal("Nội dung của An Nguyễn", detail.GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/contacts/9999")).StatusCode);
    }

    [Fact]
    public async Task List_searches_filters_sorts_and_pages()
    {
        await SeedAsync(("Bình", "New", 0), ("An", "Read", 1), ("Chi", "New", 2), ("Ếch", "Resolved", 3));
        using var admin = await LoginAsync("admin@example.test");

        Assert.Equal(["Ếch", "Chi", "An", "Bình"], await NamesAsync(admin, ""));
        Assert.Equal(["An", "Bình", "Chi", "Ếch"], await NamesAsync(admin, "sortBy=name&sortOrder=asc"));
        Assert.Equal(["Bình", "Chi", "An", "Ếch"], await NamesAsync(admin, "sortBy=status&sortOrder=asc"));
        Assert.Equal(["Chi", "Bình"], await NamesAsync(admin, "status=New"));
        // Tìm không phân biệt hoa thường, có phân biệt dấu, nhận cả chữ dạng tổ hợp.
        Assert.Equal(["Ếch"], await NamesAsync(admin, "search=" + Uri.EscapeDataString("e\u0302\u0301ch")));
        Assert.Empty(await NamesAsync(admin, "search=ech"));
        Assert.Empty(await NamesAsync(admin, "search=%25"));
        // Mốc dữ liệu 21–24/12, mỗi dòng đúng 00:00 UTC: ngày cuối vẫn được tính.
        Assert.Equal(["Chi", "An"], await NamesAsync(admin, "fromDate=2026-12-22&toDate=2026-12-23"));

        var page = await ListAsync(admin, "pageSize=3&page=2");
        Assert.Equal(4, page.GetProperty("totalItems").GetInt32());
        Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
        Assert.Equal("Bình", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("name").GetString());
        Assert.Empty(await NamesAsync(admin, "page=99"));
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=2147483647")]
    [InlineData("pageSize=51")]
    [InlineData("status=Deleted")]
    [InlineData("sortBy=message")]
    [InlineData("sortOrder=up")]
    [InlineData("fromDate=hom-nay")]
    [InlineData("fromDate=2026-12-23&toDate=2026-12-22")]
    [InlineData("toDate=9999-12-31")]
    public async Task Invalid_list_query_returns_400(string query)
    {
        using var admin = await LoginAsync("admin@example.test");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/admin/contacts?" + query)).StatusCode);
    }

    [Fact]
    public async Task Status_moves_forward_only_and_increases_the_version()
    {
        var id = (await SeedAsync(("An", "New", 0)))[0];
        using var admin = await LoginAsync("admin@example.test");

        var read = await SetStatusAsync(admin, id, "Read", 1);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(2, (await JsonAsync(read)).GetProperty("version").GetInt32());

        await AssertConflictAsync(await SetStatusAsync(admin, id, "Resolved", 1), "stale_version");
        await AssertConflictAsync(await SetStatusAsync(admin, id, "New", 2), "invalid_status_change");
        Assert.Equal(HttpStatusCode.OK, (await SetStatusAsync(admin, id, "Resolved", 2)).StatusCode);
        await AssertConflictAsync(await SetStatusAsync(admin, id, "Read", 3), "invalid_status_change");
        Assert.Equal(HttpStatusCode.BadRequest, (await SetStatusAsync(admin, id, "Deleted", 3)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetStatusAsync(admin, 9999, "Read", 1)).StatusCode);
    }

    [Fact]
    public async Task Two_admins_saving_the_same_version_only_one_succeeds()
    {
        var id = (await SeedAsync(("An", "New", 0)))[0];
        await using var first = OpenDb();
        await using var second = OpenDb();
        // Cả hai đã đọc version 1 trước khi có ai ghi.
        var a = await first.Set<Contact>().SingleAsync(c => c.Id == id);
        await second.Set<Contact>().SingleAsync(c => c.Id == id);
        a.Status = "Read";
        a.Version++;
        await first.SaveChangesAsync();

        var (result, _) = await new ContactService(second, TimeProvider.System)
            .UpdateStatusAsync(id, new UpdateContactStatusRequest { Status = "Resolved", Version = 1 }, default);
        Assert.Equal(ContactUpdateResult.StaleVersion, result);
    }

    private WebApplicationFactory<Program> CreateFactory(int contactsPerMinute) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
            builder.UseSetting("Contacts:RequestsPerMinute", contactsPerMinute.ToString());
        });

    private HttpClient NewClient() => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    private BlogDbContext OpenDb() => new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseSqlite($"Data Source={database};Pooling=False").Options);

    private static Dictionary<string, string?> Form(string name = "Khách", string subject = "Chủ đề",
        string message = "Nội dung liên hệ thử") =>
        new() { ["name"] = name, ["email"] = "khach@example.test", ["subject"] = subject, ["message"] = message };

    private async Task<int[]> SeedAsync(params (string Name, string Status, int Day)[] rows)
    {
        await using var db = OpenDb();
        var contacts = rows.Select(row =>
        {
            var at = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc).AddDays(row.Day);
            return new Contact
            {
                Name = row.Name.PadRight(2), Email = "khach@example.test", Subject = "Chủ đề",
                Message = $"Nội dung của {row.Name}", SearchText = SearchKey.From(row.Name),
                Status = row.Status, CreatedAt = at, UpdatedAt = at,
            };
        }).ToArray();
        db.AddRange(contacts);
        await db.SaveChangesAsync();
        return contacts.Select(c => c.Id).ToArray();
    }

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = NewClient();
        var response = await SendAsync(client, HttpMethod.Post, "/api/auth/login", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        var csrf = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", csrf!["token"]);
        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SetStatusAsync(HttpClient client, int id, string status, int version) =>
        SendAsync(client, HttpMethod.Put, $"/api/admin/contacts/{id}/status", new { status, version });

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await JsonAsync(response)).GetProperty("code").GetString());
    }

    private static async Task<JsonElement> ListAsync(HttpClient admin, string query)
    {
        var response = await admin.GetAsync("/api/admin/contacts?" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    private static async Task<string[]> NamesAsync(HttpClient admin, string query) =>
        (await ListAsync(admin, query)).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()!).ToArray();

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();
}
