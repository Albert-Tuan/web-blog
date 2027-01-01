using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WebBlog.Api.Modules.Services;
using WebBlog.Api.Shared;
using static Services.Tests.ApiHost;

namespace Services.Tests;

/// <summary>S2–S4: quyền đọc Premium, dashboard, thanh toán VNPAY (chữ ký thật, khóa test) và lịch sử.</summary>
public sealed class PaymentsTests : IAsyncLifetime
{
    private static readonly DateTime Start = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
    private readonly ApiHost host = new();
    private HttpClient guest = null!;
    private HttpClient user = null!;

    public async Task InitializeAsync()
    {
        await host.StartAsync();
        guest = host.NewClient();
        user = await host.LoginAsync("user@example.test");
    }

    public async Task DisposeAsync() => await host.DisposeAsync();

    // ---------- Tạo đơn ----------

    [Fact]
    public async Task Plan_is_public_and_comes_from_the_database()
    {
        var plan = await JsonAsync(await guest.GetAsync("/api/premium/plan"));
        Assert.Equal("DD30", plan.GetProperty("code").GetString());
        Assert.Equal(29000, plan.GetProperty("priceVnd").GetInt64());
        Assert.Equal(30, plan.GetProperty("durationDays").GetInt32());
        Assert.Equal("VND", plan.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task Checkout_url_carries_the_saved_order_and_a_valid_signature()
    {
        var order = await BuyAsync(user);
        var url = new Uri(order.GetProperty("checkoutUrl").GetString()!);
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("2900000", query["vnp_Amount"]);
        Assert.Equal(TmnCode, query["vnp_TmnCode"]);
        Assert.Equal(order.GetProperty("orderRef").GetString(), query["vnp_TxnRef"]);
        // Ký lại đúng chuỗi trên URL, độc lập với code của VnpayGateway.
        var parts = url.Query[1..].Split("&vnp_SecureHash=");
        Assert.Equal(Sign(parts[0]), parts[1]);
        Assert.DoesNotContain(HashSecret, url.ToString());
    }

    [Fact]
    public async Task Same_request_id_sent_in_parallel_creates_one_order()
    {
        var id = Guid.NewGuid();
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateAsync(user, id)));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        await using var db = host.OpenDb();
        Assert.Equal(1, await db.Set<Payment>().CountAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await CreateAsync(user, id, "GOI-KHAC")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CreateAsync(user, Guid.NewGuid(), "GOI-KHAC")).StatusCode);
    }

    [Fact]
    public async Task Create_rejects_guests_admins_and_missing_configuration()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await CreateAsync(guest, Guid.NewGuid())).StatusCode);
        using var admin = await host.LoginAsync("admin@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(admin, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SendAsync(user, HttpMethod.Post, "/api/payments", new { planCode = "DD30" })).StatusCode);

        Assert.False(new VnpayGateway(Microsoft.Extensions.Options.Options.Create(new VnpayOptions())).IsConfigured);
    }

    [Fact]
    public async Task Changing_the_plan_does_not_change_old_orders()
    {
        var order = await BuyAsync(user);
        await ExecuteAsync("UPDATE PremiumPlans SET PriceVnd = 99000, DurationDays = 7");
        Assert.Equal("00", await IpnAsync(order));
        var detail = await JsonAsync(await user.GetAsync($"/api/me/payments/{Ref(order)}"));
        Assert.Equal(29000, detail.GetProperty("amountVnd").GetInt64());
        Assert.Equal(TimeSpan.FromDays(30), detail.GetProperty("endsAt").GetDateTime() - detail.GetProperty("startsAt").GetDateTime());
    }

    // ---------- IPN ----------

    [Fact]
    public async Task Return_alone_never_opens_premium_but_ipn_does()
    {
        var order = await BuyAsync(user);
        var back = await guest.GetAsync("/api/payments/vnpay/return?" + IpnQuery(order));
        Assert.Equal(HttpStatusCode.SeeOther, back.StatusCode);
        Assert.Equal($"/payment/result?orderRef={Ref(order)}", back.Headers.Location!.ToString());
        Assert.False(await IsPremiumAsync(user));

        Assert.Equal("00", await IpnAsync(order));
        // Không cần đăng nhập lại.
        Assert.True(await IsPremiumAsync(user));
        using var other = await host.LoginAsync("other@example.test");
        Assert.False(await IsPremiumAsync(other));
    }

    [Fact]
    public async Task Return_cannot_redirect_to_another_site()
    {
        var back = await guest.GetAsync("/api/payments/vnpay/return?vnp_TxnRef=" + Uri.EscapeDataString("//evil.test/&x=1"));
        Assert.Equal("/payment/result?orderRef=%2F%2Fevil.test%2F%26x%3D1", back.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Repeated_and_parallel_ipn_create_one_period()
    {
        var order = await BuyAsync(user);
        var codes = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => IpnAsync(order)));
        Assert.Single(codes, "00");
        Assert.Equal(4, codes.Count(code => code == "02"));
        var before = await PeriodsAsync();
        Assert.Equal("02", await IpnAsync(order));
        Assert.Equal(before, await PeriodsAsync());
        Assert.Single(before);
    }

    [Fact]
    public async Task Two_orders_confirmed_together_give_two_joined_periods()
    {
        var first = await BuyAsync(user);
        var second = await BuyAsync(user);
        Assert.Equal(["00", "00"], await Task.WhenAll(IpnAsync(first, txn: "111"), IpnAsync(second, txn: "222")));
        var periods = await PeriodsAsync();
        Assert.Equal(2, periods.Length);
        Assert.Equal(periods[0].End, periods[1].Start);
        Assert.Equal(TimeSpan.FromDays(60), periods[1].End - periods[0].Start);
    }

    [Theory]
    [InlineData("vnp_SecureHash", "00", "97")]
    [InlineData("vnp_TmnCode", "MERCHANTKHAC", "97")]
    [InlineData("vnp_CurrCode", "USD", "97")]
    [InlineData("vnp_Amount", "2900", "04")]
    [InlineData("vnp_Amount", "2900001", "04")]
    [InlineData("vnp_TxnRef", "KHONGCO", "01")]
    [InlineData("vnp_TransactionStatus", "01", "99")]
    [InlineData("vnp_TransactionStatus", "07", "99")]
    [InlineData("vnp_ResponseCode", "07", "99")]
    [InlineData("vnp_TransactionNo", "", "99")]
    public async Task Ipn_that_does_not_match_changes_nothing(string field, string value, string expectedCode)
    {
        var order = await BuyAsync(user);
        Assert.Equal(expectedCode, await IpnAsync(order, change: (field, value)));
        Assert.Equal("Pending", await StatusAsync(order));
        Assert.Empty(await PeriodsAsync());
        // Thông báo đúng đến sau vẫn được xử lý.
        Assert.Equal("00", await IpnAsync(order));
    }

    [Fact]
    public async Task Edited_amount_without_resigning_is_rejected()
    {
        var order = await BuyAsync(user);
        var query = IpnQuery(order).Replace("vnp_Amount=2900000", "vnp_Amount=100");
        Assert.Equal("97", await RspCodeAsync(await guest.GetAsync("/api/payments/vnpay/ipn?" + query)));
    }

    [Fact]
    public async Task Failed_order_stays_failed_and_paid_order_stays_paid()
    {
        var failed = await BuyAsync(user);
        Assert.Equal("00", await IpnAsync(failed, response: "24", status: "02"));
        Assert.Equal("02", await IpnAsync(failed));
        Assert.Equal("Failed", await StatusAsync(failed));
        Assert.False(await IsPremiumAsync(user));

        var paid = await BuyAsync(user);
        Assert.Equal("00", await IpnAsync(paid));
        Assert.Equal("02", await IpnAsync(paid, response: "24", status: "02"));
        Assert.Equal("Paid", await StatusAsync(paid));
    }

    [Fact]
    public async Task One_provider_transaction_cannot_pay_two_orders()
    {
        var first = await BuyAsync(user);
        var second = await BuyAsync(user);
        Assert.Equal("00", await IpnAsync(first, txn: "555"));
        Assert.Equal("99", await IpnAsync(second, txn: "555"));
        Assert.Equal("Pending", await StatusAsync(second));
        Assert.Single(await PeriodsAsync());
    }

    [Fact]
    public async Task Error_after_marking_paid_rolls_back_and_can_be_retried()
    {
        var order = await BuyAsync(user);
        await ExecuteAsync("CREATE TRIGGER fail_period BEFORE INSERT ON Subscriptions BEGIN SELECT RAISE(ABORT, 'loi thu'); END");
        Assert.Equal("99", await IpnAsync(order));
        Assert.Equal("Pending", await StatusAsync(order));
        await ExecuteAsync("DROP TRIGGER fail_period");
        Assert.Equal("00", await IpnAsync(order));
        Assert.Single(await PeriodsAsync());
    }

    // ---------- Quyền đọc ----------

    [Fact]
    public async Task Reader_checks_exact_boundaries_joins_periods_and_stops_at_gaps()
    {
        var userId = await host.UserIdAsync("user@example.test");
        var otherId = await host.UserIdAsync("other@example.test");
        var half = TimeSpan.FromMilliseconds(500);
        await SeedPeriodAsync(userId, Start, Start.AddDays(30));
        await SeedPeriodAsync(userId, Start.AddDays(30), Start.AddDays(60) + half);
        await SeedPeriodAsync(userId, Start.AddDays(90), Start.AddDays(120));
        await SeedPeriodAsync(otherId, Start.AddDays(60), Start.AddDays(90));

        Assert.Null(await ReadAsync(userId, Start.AddTicks(-1)));
        Assert.Equal(Start.AddDays(60) + half, await ReadAsync(userId, Start));
        Assert.Equal(Start.AddDays(60) + half, await ReadAsync(userId, Start.AddDays(30)));
        Assert.Equal(Start.AddDays(60) + half, await ReadAsync(userId, Start.AddDays(60)));
        Assert.Null(await ReadAsync(userId, Start.AddDays(60) + half));
        Assert.Equal(Start.AddDays(120), await ReadAsync(userId, Start.AddDays(90)));
        Assert.Null(await ReadAsync(userId, Start.AddDays(120)));
        Assert.Equal(DateTimeKind.Utc, (await ReadAsync(userId, Start))!.Value.Kind);
    }

    [Fact]
    public async Task Pending_and_failed_orders_never_grant_access()
    {
        var userId = await host.UserIdAsync("user@example.test");
        await SeedPeriodAsync(userId, Start, Start.AddDays(30), PaymentStatus.Pending);
        await SeedPeriodAsync(userId, Start, Start.AddDays(30), PaymentStatus.Failed);
        Assert.Null(await ReadAsync(userId, Start.AddDays(1)));
    }

    [Fact]
    public async Task Access_query_uses_indexes()
    {
        await using var db = host.OpenDb();
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            EXPLAIN QUERY PLAN SELECT s.EndsAt FROM Subscriptions s JOIN Payments p ON p.Id = s.PaymentId
            WHERE p.UserId = 1 AND p.Status = 'Paid' AND s.EndsAt > '2026-12-21 00:00:00.0000000' ORDER BY s.StartsAt, s.PaymentId
            """;
        await using var reader = await command.ExecuteReaderAsync();
        var plan = new StringBuilder();
        while (await reader.ReadAsync()) plan.AppendLine(reader.GetString(3));
        Assert.Contains("IX_Payments_UserId", plan.ToString());
        Assert.Contains("IX_Subscriptions_PaymentId", plan.ToString());
        Assert.DoesNotContain("SCAN", plan.ToString());
    }

    // ---------- Lịch sử và quản trị ----------

    [Fact]
    public async Task History_only_shows_own_orders()
    {
        var order = await BuyAsync(user);
        using var other = await host.LoginAsync("other@example.test");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/me/payments/{Ref(order)}")).StatusCode);
        Assert.Equal(0, (await JsonAsync(await other.GetAsync("/api/me/payments"))).GetProperty("totalItems").GetInt32());

        var item = (await JsonAsync(await user.GetAsync("/api/me/payments"))).GetProperty("items")[0];
        Assert.Equal(Ref(order), item.GetProperty("orderRef").GetString());
        Assert.False(item.TryGetProperty("checkoutUrl", out _));
        var detail = await JsonAsync(await user.GetAsync($"/api/me/payments/{Ref(order)}"));
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("endsAt").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/me/payments")).StatusCode);
    }

    [Theory]
    [InlineData("/api/me/payments")]
    [InlineData("/api/admin/payments")]
    public async Task Payment_lists_search_filter_sort_and_page(string path)
    {
        using var client = path.Contains("admin") ? await host.LoginAsync("admin@example.test") : null;
        var reader = client ?? user;
        var userId = await host.UserIdAsync("user@example.test");
        await SeedPeriodAsync(userId, Start, Start.AddDays(30), PaymentStatus.Paid, "DDAAA", 300);
        await SeedPeriodAsync(userId, Start.AddDays(1), Start.AddDays(31), PaymentStatus.Failed, "DDBBB", 100);
        await SeedPeriodAsync(userId, Start.AddDays(2), Start.AddDays(32), PaymentStatus.Pending, "DDCCC", 200);

        async Task<string[]> Refs(string query)
        {
            var response = await reader.GetAsync($"{path}?{query}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await JsonAsync(response)).GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("orderRef").GetString()!).ToArray();
        }

        Assert.Equal(["DDCCC", "DDBBB", "DDAAA"], await Refs(""));
        Assert.Equal(["DDBBB", "DDCCC", "DDAAA"], await Refs("sortBy=amountVnd&sortOrder=asc"));
        Assert.Equal(["DDCCC", "DDAAA", "DDBBB"], await Refs("sortBy=status"));
        Assert.Equal(["DDAAA"], await Refs("search=aaa"));
        Assert.Equal(["DDBBB"], await Refs("status=Failed"));
        Assert.Equal(["DDBBB"], await Refs("fromDate=2026-12-22&toDate=2026-12-22"));
        Assert.Equal(["DDAAA"], await Refs("pageSize=2&page=2"));
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync($"{path}?status=Refunded")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.GetAsync($"{path}?sortBy=userId")).StatusCode);
    }

    [Fact]
    public async Task Admin_can_find_by_user_id_and_sees_a_masked_transaction()
    {
        var order = await BuyAsync(user);
        await IpnAsync(order, txn: "14226112");
        using var admin = await host.LoginAsync("admin@example.test");
        var userId = await host.UserIdAsync("user@example.test");
        var list = await JsonAsync(await admin.GetAsync($"/api/admin/payments?search={userId}&status=Paid"));
        Assert.Contains(list.GetProperty("items").EnumerateArray(), item => item.GetProperty("userId").GetInt32() == userId);
        var detail = await JsonAsync(await admin.GetAsync($"/api/admin/payments/{Ref(order)}"));
        Assert.Equal("****6112", detail.GetProperty("providerTxnId").GetString());

        foreach (var path in new[] { "/api/admin/payments", $"/api/admin/payments/{Ref(order)}", "/api/admin/dashboard" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(path)).StatusCode);
        }
    }

    [Fact]
    public async Task Dashboard_counts_only_paid_orders_as_revenue()
    {
        var paid = await BuyAsync(user);
        await IpnAsync(paid);
        await BuyAsync(user);
        await IpnAsync(await BuyAsync(user), response: "24", status: "02");
        await SendAsync(guest, HttpMethod.Post, "/api/contacts",
            new { name = "Khách", email = "khach@example.test", subject = "Chủ đề", message = "Nội dung liên hệ" });

        using var admin = await host.LoginAsync("admin@example.test");
        var data = await JsonAsync(await admin.GetAsync("/api/admin/dashboard"));
        Assert.Equal(1, data.GetProperty("paidOrders").GetInt32());
        Assert.Equal(29000, data.GetProperty("revenueVnd").GetInt64());
        Assert.Equal(1, data.GetProperty("newContacts").GetInt32());
        Assert.Equal(3, data.GetProperty("activeUsers").GetInt32());
        Assert.Equal(8, data.GetProperty("publishedPosts").GetInt32());
    }

    // ---------- Mail ----------

    [Fact]
    public void Smtp_is_used_only_when_a_mail_host_is_configured()
    {
        Assert.IsNotType<SmtpMailSender>(host.Factory.Services.GetRequiredService<IMailSender>());
        using var factory = host.CreateFactory(new() { ["Mail:Host"] = "smtp.example.test", ["Mail:From"] = "devdiary@example.test" });
        Assert.IsType<SmtpMailSender>(factory.Services.GetRequiredService<IMailSender>());
    }

    [Fact]
    public async Task Mail_failure_is_reported_as_unavailable()
    {
        var sender = new SmtpMailSender(Microsoft.Extensions.Options.Options.Create(
            new MailOptions { Host = "127.0.0.1", Port = 1, From = "devdiary@example.test" }), NullLogger<SmtpMailSender>.Instance);
        await Assert.ThrowsAsync<MailUnavailableException>(() =>
            sender.SendVerificationAsync("khach@example.test", "https://devdiary.example.test/verify-email#token=x", default));
    }

    [Fact]
    public async Task Admin_password_stays_changed_when_smtp_is_down()
    {
        // Cổng 1 không có SMTP: gửi thông báo sẽ lỗi sau khi mật khẩu đã lưu.
        await using var factory = host.CreateFactory(new()
            { ["Mail:Host"] = "127.0.0.1", ["Mail:Port"] = "1", ["Mail:From"] = "devdiary@example.test" });
        var otherId = await host.UserIdAsync("other@example.test");
        await ExecuteAsync($"UPDATE Users SET RoleId = 2 WHERE Id = {otherId}");
        using var admin = await host.LoginAsync("admin@example.test", factory);

        var response = await SendAsync(admin, HttpMethod.Put, $"/api/admin/admins/{otherId}/password",
            new { newPassword = "Mat-khau-moi-456", version = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.True(body.GetProperty("passwordChanged").GetBoolean());
        Assert.False(body.GetProperty("notificationSent").GetBoolean());
        Assert.Equal("password_changed_mail_unavailable", body.GetProperty("warning").GetString());

        var login = await SendAsync(guest, HttpMethod.Post, "/api/auth/admin-login",
            new { email = "other@example.test", password = "Mat-khau-moi-456" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    // ---------- Hàm phụ ----------

    private static string Ref(JsonElement order) => order.GetProperty("orderRef").GetString()!;

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, Guid id, string planCode = "DD30") =>
        SendAsync(client, HttpMethod.Post, "/api/payments", new { planCode, clientRequestId = id });

    private static async Task<JsonElement> BuyAsync(HttpClient client)
    {
        var response = await CreateAsync(client, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await JsonAsync(response);
    }

    private static string Sign(string text) => Convert.ToHexString(
        HMACSHA512.HashData(Encoding.UTF8.GetBytes(HashSecret), Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>Dựng thông báo như VNPAY gửi; change sửa một trường trước khi ký (hoặc sửa chính chữ ký).</summary>
    private static string IpnQuery(JsonElement order, string txn = "14226112", string response = "00", string status = "00",
        (string Field, string Value)? change = null)
    {
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Amount"] = "2900000", ["vnp_BankCode"] = "NCB", ["vnp_OrderInfo"] = "Thanh toan don hang: 5",
            ["vnp_PayDate"] = "20261221170112", ["vnp_ResponseCode"] = response, ["vnp_TmnCode"] = TmnCode,
            ["vnp_TransactionNo"] = txn, ["vnp_TransactionStatus"] = status, ["vnp_TxnRef"] = Ref(order),
        };
        if (change is { } edit && edit.Field != "vnp_SecureHash") data[edit.Field] = edit.Value;
        var query = string.Join('&', data.Where(p => p.Value != "").Select(p => $"{p.Key}={WebUtility.UrlEncode(p.Value)}"));
        return $"{query}&vnp_SecureHash={(change?.Field == "vnp_SecureHash" ? change.Value.Value : Sign(query))}";
    }

    private async Task<string> IpnAsync(JsonElement order, string txn = "14226112", string response = "00", string status = "00",
        (string Field, string Value)? change = null) =>
        await RspCodeAsync(await guest.GetAsync("/api/payments/vnpay/ipn?" + IpnQuery(order, txn, response, status, change)));

    private static async Task<string> RspCodeAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("RspCode").GetString()!;
    }

    private static async Task<bool> IsPremiumAsync(HttpClient client) =>
        (await JsonAsync(await client.GetAsync("/api/me/premium"))).GetProperty("isPremium").GetBoolean();

    private async Task<string> StatusAsync(JsonElement order)
    {
        await using var db = host.OpenDb();
        var orderRef = Ref(order);
        return await db.Set<Payment>().Where(p => p.OrderRef == orderRef).Select(p => p.Status).SingleAsync();
    }

    private async Task<(DateTime Start, DateTime End)[]> PeriodsAsync()
    {
        await using var db = host.OpenDb();
        return (await db.Set<Subscription>().OrderBy(s => s.StartsAt).ToListAsync()).Select(s => (s.StartsAt, s.EndsAt)).ToArray();
    }

    private async Task<DateTime?> ReadAsync(int userId, DateTime now)
    {
        await using var db = host.OpenDb();
        return await new PremiumReader(db, NullLogger<PremiumReader>.Instance).ActiveUntilAsync(userId, now, default);
    }

    private async Task SeedPeriodAsync(int userId, DateTime start, DateTime end,
        string status = PaymentStatus.Paid, string? orderRef = null, long amount = 29000)
    {
        await using var db = host.OpenDb();
        var id = Guid.NewGuid().ToString();
        db.Add(new Subscription
        {
            StartsAt = start, EndsAt = end,
            Payment = new Payment
            {
                OrderRef = orderRef ?? id, ClientRequestId = id, UserId = userId, PlanId = 1, AmountVnd = amount, DurationDays = 30,
                Provider = "VNPAY", Status = status, CreatedAt = start, UpdatedAt = start,
                PaidAt = status == PaymentStatus.Paid ? start : null,
            },
        });
        await db.SaveChangesAsync();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = host.OpenDb();
        await db.Database.ExecuteSqlRawAsync(sql);
    }
}
