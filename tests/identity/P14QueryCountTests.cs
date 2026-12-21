using System.Data.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// P14-12 (R1-03): đo số SQL command thật của một lần xác minh phiên hợp lệ bằng interceptor
/// chỉ gắn vào DbContext của fixture. Không tính schema/seed/login/controller/teardown.
/// </summary>
public sealed class P14QueryCountTests
{
    private sealed class CountingInterceptor : DbCommandInterceptor
    {
        public int Reads { get; private set; }
        public int Writes { get; private set; }

        private void Count(DbCommand command) =>
            _ = command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
                ? Reads++ : Writes++;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Count(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Count(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Count(command);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task P14_12_session_validation_uses_one_query_and_actor_and_policy_add_none()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            int userId;
            string sessionId;
            // Fixture hoàn chỉnh TRƯỚC khi đo.
            await using (var setup = P11Db.Open(path))
            {
                var user = P11Db.NewUser("count@example.test", roleId: 2, displayName: "Đếm Truy Vấn");
                user.EmailConfirmed = true;
                setup.Users.Add(user);
                await setup.SaveChangesAsync();
                userId = user.Id;
                sessionId = Guid.NewGuid().ToString("N");
                setup.AuthSessions.Add(new WebBlog.Api.Models.AuthSession { Id = sessionId, UserId = userId, ExpiresAt = DateTime.UtcNow.AddHours(1) });
                await setup.SaveChangesAsync();
            }

            var counter = new CountingInterceptor();
            await using var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
                .UseSqlite($"Data Source={path};Pooling=False;Foreign Keys=True")
                .AddInterceptors(counter).Options);

            var identity = await new SessionValidator(db, TimeProvider.System)
                .ValidateAsync(sessionId, userId.ToString(), CancellationToken.None);
            Assert.NotNull(identity);
            Assert.Equal(1, counter.Reads); // Đúng một SQL command validation.
            Assert.Equal(0, counter.Writes);

            // Actor và handler không phát sinh SQL: chúng chỉ đọc principal đã dựng.
            var principal = SessionValidator.BuildPrincipal(identity!);
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
            Assert.Equal(new Actor(userId, "Đếm Truy Vấn", true), new CurrentActor(accessor).Value);
            var handler = new AdminAuthorizationHandler(new CurrentActor(accessor));
            var context = new Microsoft.AspNetCore.Authorization.AuthorizationHandlerContext(
                [new AdminRequirement()], principal, null);
            await handler.HandleAsync(context);
            Assert.True(context.HasSucceeded);
            Assert.Equal(1, counter.Reads);
            Assert.Equal(0, counter.Writes);
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
