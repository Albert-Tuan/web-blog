using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

public sealed class IntegrationAuditReliability
{
    [Fact]
    public async Task Deleted_but_active_account_does_not_verify_or_receive_another_email()
    {
        await using var host = new P11Host();
        await host.StartAsync();
        const string email = "deleted-control@example.test";
        using var registration = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Deleted Control", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Accepted, registration.StatusCode);
        var token = Assert.Single(host.Mail.Verifications).Url.Split("#token=")[1];
        int version;
        DateTime updatedAt;
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync();
            Assert.True(user.IsActive);
            Assert.Null(user.DeletedAt);
            version = user.Version;
            updatedAt = user.UpdatedAt;
            // Cô lập cờ DeletedAt. Luồng xóa qua API và tăng Version được kiểm ở P4.
            user.DeletedAt = user.CreatedAt;
            // Outside cooldown so a throttled request cannot masquerade as a deleted account.
            var proof = await db.EmailVerifications.SingleAsync();
            proof.CreatedAt = proof.CreatedAt.AddMinutes(-2);
            await db.SaveChangesAsync();
        }
        using var verify = await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token });
        using var resend = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email });
        Assert.Equal(HttpStatusCode.BadRequest, verify.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, resend.StatusCode);
        Assert.Single(host.Mail.Verifications);
        await using var check = await host.OpenDbAsync();
        var account = await check.Users.IgnoreQueryFilters().SingleAsync();
        Assert.True(account.IsActive);
        Assert.Equal(account.CreatedAt, account.DeletedAt);
        Assert.Equal(version, account.Version);
        Assert.Equal(updatedAt, account.UpdatedAt);
        Assert.False(account.EmailConfirmed);
        Assert.Null((await check.EmailVerifications.SingleAsync()).UsedAt);
        Assert.False(await check.AuthSessions.AnyAsync());
    }

    [Fact]
    public async Task Google_setup_from_two_signed_in_devices_commits_once_and_ends_both_sessions()
    {
        await using var host = new P11Host();
        await host.StartAsync();
        var identity = new GoogleIdentity("audit-subject", "device@example.test", true, "Device Control");
        await using var first = host.Factory.Services.CreateAsyncScope();
        await using var second = host.Factory.Services.CreateAsyncScope();
        var a = first.ServiceProvider.GetRequiredService<GoogleAccountService>();
        var b = second.ServiceProvider.GetRequiredService<GoogleAccountService>();
        var one = await a.SignInAsync(identity, "site", CancellationToken.None);
        var two = await b.SignInAsync(identity, "site", CancellationToken.None);
        Assert.True(one.Succeeded && two.Succeeded);
        Assert.Equal(one.UserId, two.UserId);
        await using (var before = await host.OpenDbAsync())
        {
            Assert.Equal(2, await before.AuthSessions.CountAsync());
            var user = await before.Users.SingleAsync();
            Assert.Null(user.PasswordHash);
            Assert.Equal(1, user.Version);
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<GoogleOutcomeCode> Submit(GoogleAccountService service, GoogleAccountService.Outcome login)
        {
            await gate.Task;
            var outcome = await service.SetupPasswordAsync(login.UserId!.Value, login.SessionId!,
                identity, P11Host.Password, CancellationToken.None);
            return outcome.Code;
        }
        var left = Submit(a, one);
        var right = Submit(b, two);
        gate.SetResult();
        var results = await Task.WhenAll(left, right);
        await using var db = await host.OpenDbAsync();
        var after = await db.Users.SingleAsync();
        Assert.NotNull(after.PasswordHash);
        Assert.Equal(2, after.Version);
        Assert.False(await db.AuthSessions.AnyAsync());
        Assert.Single(results, code => code == GoogleOutcomeCode.Ok);
        Assert.Single(results, code => code == GoogleOutcomeCode.AccountUnavailable);
    }
}
