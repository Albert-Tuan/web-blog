using Microsoft.EntityFrameworkCore;

namespace Module.Tests;

/// <summary>P11-08: Version là concurrency token; stale update từ context cũ bị DbUpdateConcurrencyException.</summary>
public sealed class P11ConcurrencyTests
{
    [Fact]
    public async Task P11_08_stale_update_is_detected_and_the_first_write_wins()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            int userId;
            await using (var setup = P11Db.Open(path))
            {
                var user = P11Db.NewUser("a@example.test");
                setup.Users.Add(user);
                await setup.SaveChangesAsync();
                userId = user.Id;
            }

            await using var contextA = P11Db.Open(path);
            await using var contextB = P11Db.Open(path);
            var userA = await contextA.Users.SingleAsync(u => u.Id == userId);
            var userB = await contextB.Users.SingleAsync(u => u.Id == userId);
            Assert.Equal(1, userA.Version);
            Assert.Equal(1, userB.Version);

            // A ghi và tăng Version rõ ràng lên 2; mapping không tự tăng.
            userA.DisplayName = "Tên do A";
            userA.Version++;
            await contextA.SaveChangesAsync();
            Assert.Equal(2, userA.Version);

            // B ghi từ bản cũ Version=1 → EF thêm WHERE Version=1, không khớp dòng nào.
            userB.DisplayName = "Tên do B";
            userB.Version++;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => contextB.SaveChangesAsync());

            await using var fresh = P11Db.Open(path);
            var reloaded = await fresh.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
            Assert.Equal("Tên do A", reloaded.DisplayName);
            Assert.Equal(2, reloaded.Version);
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
