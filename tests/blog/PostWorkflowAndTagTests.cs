using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Contracts;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class PostWorkflowAndTagTests
{
    [Fact]
    public async Task B03_B06_Author_and_admin_lifecycle_visibility_premium_categories_and_counts()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();

        using var an = await host.CreateLoggedInClientAsync("an@example.test");
        using var binh = await host.CreateLoggedInClientAsync("binh@example.test");
        using var chi = await host.CreateLoggedInClientAsync("chi@example.test", adminLogin: true);
        using var guest = host.CreateHttpsClient();

        // Admin tạo danh mục mới, trùng tên trả 409.
        var catRes = await BlogHost.SendCsrfAsync(chi, HttpMethod.Post, "/api/admin/categories",
            new { name = "Lập trình C#", description = "Bài viết .NET" });
        Assert.Equal(HttpStatusCode.Created, catRes.StatusCode);
        var cat = await catRes.Content.ReadFromJsonAsync<CategorySummaryDto>();
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await BlogHost.SendCsrfAsync(chi, HttpMethod.Post, "/api/admin/categories", new { name = "lập trình c#" })).StatusCode);

        // User 101 tạo Draft (PublishedAt == null), /posts/{id} trả 404, /me/posts/{id} trả 200.
        var createRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
        {
            title = "Nháp của An", excerpt = "Tóm tắt", content = "<p>Nội dung nháp</p>",
            categoryId = cat!.Id, tags = new[] { "DotNet" }, status = "Draft"
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var draft = await createRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.Equal("An", draft!.Author);
        Assert.Null(draft.PublishedAt);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/posts/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await an.GetAsync($"/api/posts/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await an.GetAsync($"/api/me/posts/{draft.Id}")).StatusCode);

        // Category count công khai = 0 khi chỉ có Draft, admin count = 1.
        var pubCats = await guest.GetFromJsonAsync<PageResult<CategorySummaryDto>>("/api/categories?search=C%23");
        var admCats = await chi.GetFromJsonAsync<PageResult<CategorySummaryDto>>("/api/admin/categories?search=C%23");
        Assert.Equal(0, pubCats!.Items[0].PostCount);
        Assert.Equal(1, admCats!.Items[0].PostCount);

        // An publish bài → PublishedAt được đặt một lần.
        var pubRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Put, $"/api/posts/{draft.Id}", new
        {
            title = "Bài của An", excerpt = "Tóm tắt", content = "<p>Nội dung đã đăng</p>",
            categoryId = cat.Id, tags = new[] { "DotNet" }, status = "Published", version = draft.Version
        });
        Assert.Equal(HttpStatusCode.OK, pubRes.StatusCode);
        var published = await pubRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.NotNull(published!.PublishedAt);
        var firstPubAt = published.PublishedAt;

        // 102 không sửa/xóa được bài 101; Admin không thể xóa danh mục đang có bài (409 category_in_use) hoặc Id=1.
        Assert.Equal(HttpStatusCode.Forbidden, (await BlogHost.SendCsrfAsync(binh, HttpMethod.Put, $"/api/posts/{draft.Id}", new
        {
            title = "Hack", excerpt = "e", content = "<p>c</p>", categoryId = cat.Id, tags = Array.Empty<string>(), status = "Published", version = published.Version
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await BlogHost.SendCsrfAsync(chi, HttpMethod.Delete, $"/api/admin/categories/{cat.Id}?version={cat.Version}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await BlogHost.SendCsrfAsync(chi, HttpMethod.Delete, "/api/admin/categories/1?version=1")).StatusCode);

        // Admin sửa bài của An (giữ nguyên AuthorId/Author), ẩn bài, sửa nội dung Hidden (giữ nguyên Hidden), hiện lại (giữ nguyên PublishedAt).
        var hideRes = await BlogHost.SendCsrfAsync(chi, HttpMethod.Put, $"/api/admin/posts/{draft.Id}/visibility",
            new { hidden = true, version = published.Version });
        var hidden = await hideRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.Equal(PostStatus.Hidden, hidden!.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/posts/{draft.Id}")).StatusCode);

        // An không được tự sửa bài đang Hidden; Admin PUT giữ nguyên Hidden.
        Assert.Equal(HttpStatusCode.Forbidden, (await BlogHost.SendCsrfAsync(an, HttpMethod.Put, $"/api/posts/{draft.Id}", new
        {
            title = "An sửa", excerpt = "e", content = "<p>c</p>", categoryId = cat.Id, tags = Array.Empty<string>(), status = "Published", version = hidden.Version
        })).StatusCode);
        var adminEditHidden = await (await BlogHost.SendCsrfAsync(chi, HttpMethod.Put, $"/api/admin/posts/{draft.Id}", new
        {
            title = "Admin sửa khi ẩn", excerpt = "Tóm tắt mới", content = "<p>Sửa nội dung</p>",
            categoryId = cat.Id, tags = new[] { "DotNet" }, status = "Published", version = hidden.Version
        })).Content.ReadFromJsonAsync<PostResponse>();
        Assert.Equal(PostStatus.Hidden, adminEditHidden!.Status);
        Assert.Equal(101, adminEditHidden.AuthorId);

        // Hiện lại giữ nguyên PublishedAt ban đầu.
        var unhideRes = await BlogHost.SendCsrfAsync(chi, HttpMethod.Put, $"/api/admin/posts/{draft.Id}/visibility",
            new { hidden = false, version = adminEditHidden.Version });
        var unhidden = await unhideRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.Equal(PostStatus.Published, unhidden!.Status);
        Assert.Equal(firstPubAt, unhidden.PublishedAt);

        // Admin đặt Premium → tác giả 101 chỉ đọc ở /me/posts, không tự sửa/xóa.
        var premRes = await BlogHost.SendCsrfAsync(chi, HttpMethod.Put, $"/api/admin/posts/{draft.Id}/premium",
            new { isPremium = true, version = unhidden.Version });
        var premPost = await premRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.True(premPost!.IsPremium);
        Assert.Equal(HttpStatusCode.Forbidden, (await BlogHost.SendCsrfAsync(an, HttpMethod.Delete, $"/api/posts/{draft.Id}?version={premPost.Version}")).StatusCode);

        // Admin xóa mềm bài viết → category vẫn báo category_in_use vì có tham chiếu lịch sử.
        Assert.Equal(HttpStatusCode.NoContent, (await BlogHost.SendCsrfAsync(chi, HttpMethod.Delete, $"/api/admin/posts/{draft.Id}?version={premPost.Version}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await BlogHost.SendCsrfAsync(chi, HttpMethod.Delete, $"/api/admin/categories/{cat.Id}?version={cat.Version}")).StatusCode);
    }

    [Fact]
    public async Task XB02_XB03_XB04_Tag_normalization_ordering_validation_concurrency_and_rollback()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();
        using var an = await host.CreateLoggedInClientAsync("an@example.test");
        using var chi = await host.CreateLoggedInClientAsync("chi@example.test", adminLogin: true);

        // XB02: ["Python", "SQL"] và ["SQL", "python"] → 2 Tags, 4 PostTags, giữ tên chung và thứ tự từng bài.
        var r1 = await (await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
        {
            title = "Bài 1", excerpt = "e", content = "<p>c1</p>", categoryId = 1,
            tags = new[] { "Python", "SQL" }, status = "Published"
        })).Content.ReadFromJsonAsync<PostResponse>();
        var r2 = await (await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
        {
            title = "Bài 2", excerpt = "e", content = "<p>c2</p>", categoryId = 1,
            tags = new[] { "SQL", "python" }, status = "Published"
        })).Content.ReadFromJsonAsync<PostResponse>();

        Assert.Equal(["Python", "SQL"], r1!.Tags);
        Assert.Equal(["SQL", "Python"], r2!.Tags);

        var tagStatsBefore = await an.GetFromJsonAsync<PageResult<TagSummaryDto>>("/api/tags?search=python");
        Assert.Equal(2, tagStatsBefore!.Items.Single(t => t.Name == "Python").Count);

        // XB03: Validation cho [], 10, 11 thẻ, trùng sau NFC/Trim, thẻ rỗng, quá dài.
        var tenTags = Enumerable.Range(1, 10).Select(i => $"Tag{i}").ToArray();
        var ok10 = await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
        {
            title = "10 thẻ", excerpt = "e", content = "<p>c</p>", categoryId = 1, tags = tenTags, status = "Draft"
        });
        Assert.Equal(HttpStatusCode.Created, ok10.StatusCode);

        foreach (var badTags in new[]
        {
            Enumerable.Range(1, 11).Select(i => $"T{i}").ToArray(),
            ["e\u0302\u0301", "ế"],
            ["   "],
            [new string('x', 41)],
        })
        {
            var bad = await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
            {
                title = "Bad tags", excerpt = "e", content = "<p>c</p>", categoryId = 1, tags = badTags, status = "Draft"
            });
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        // XB04: Đảo hai thẻ ["Python", "SQL"] → ["SQL", "Python"], Version tăng đúng 1; stale version trả 409.
        var swappedRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Put, $"/api/posts/{r1.Id}", new
        {
            title = r1.Title, excerpt = r1.Excerpt, content = r1.Content, categoryId = 1,
            tags = new[] { "SQL", "Python" }, status = "Published", version = r1.Version
        });
        Assert.Equal(HttpStatusCode.OK, swappedRes.StatusCode);
        var swapped = await swappedRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.Equal(r1.Version + 1, swapped!.Version);
        Assert.Equal(["SQL", "Python"], swapped.Tags);

        var staleRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Put, $"/api/posts/{r1.Id}", new
        {
            title = "Cũ", excerpt = r1.Excerpt, content = r1.Content, categoryId = 1,
            tags = new[] { "Python" }, status = "Published", version = r1.Version
        });
        Assert.Equal(HttpStatusCode.Conflict, staleRes.StatusCode);

        // XB04: Lỗi giữa xóa và thêm phải rollback nguyên bài + liên kết, không xóa thẻ chung.
        host.FaultHook.OnBeforeTagReinsert = _ => throw new InvalidOperationException("Simulated mid-tag fault");
        try
        {
            var faultRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Put, $"/api/posts/{r1.Id}", new
            {
                title = "Không được lưu", excerpt = r1.Excerpt, content = r1.Content, categoryId = 1,
                tags = new[] { "Python" }, status = "Published", version = swapped.Version
            });
            Assert.Equal(HttpStatusCode.InternalServerError, faultRes.StatusCode);
        }
        finally
        {
            host.FaultHook.OnBeforeTagReinsert = null;
        }

        var afterFault = await an.GetFromJsonAsync<PostResponse>($"/api/posts/{r1.Id}");
        Assert.Equal("Bài 1", afterFault!.Title);
        Assert.Equal(swapped.Version, afterFault.Version);
        Assert.Equal(["SQL", "Python"], afterFault.Tags);

        // Ẩn bài 1 và bỏ toàn bộ thẻ bài 2 → tag biến mất khỏi GET /api/tags, nhưng bảng Tags vẫn giữ thẻ chung.
        await BlogHost.SendCsrfAsync(chi, HttpMethod.Put, $"/api/admin/posts/{r1.Id}/visibility",
            new { hidden = true, version = afterFault.Version });
        await BlogHost.SendCsrfAsync(an, HttpMethod.Put, $"/api/posts/{r2.Id}", new
        {
            title = r2.Title, excerpt = r2.Excerpt, content = r2.Content, categoryId = 1,
            tags = Array.Empty<string>(), status = "Published", version = r2.Version
        });
        var tagStatsAfter = await an.GetFromJsonAsync<PageResult<TagSummaryDto>>("/api/tags?search=python");
        Assert.Empty(tagStatsAfter!.Items);

        await using var db = host.OpenDb();
        Assert.True(await db.Set<Tag>().AnyAsync(t => t.Name == "Python"));
    }
}
