using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WebBlog.Api.Contracts;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class PostQueryAndSearchTests
{
    [Fact]
    public async Task B01_23_posts_pagination_10_10_3_stable_sort_vietnamese_search_and_filters()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();

        var sameDate = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var html = new BlogHtmlService();
        int recursionPostId = 0;

        await using (var db = host.OpenDb())
        {
            var techCat = new Category
            {
                Id = 2, Name = "Thuật toán", NormalizedName = SearchKey.From("Thuật toán"),
                Description = "Cấu trúc dữ liệu", CreatedAt = BlogHost.DefaultUtc, Version = 1
            };
            db.Set<Category>().Add(techCat);
            var tagAlgo = new Tag { Id = 100, Name = "Giải thuật", NormalizedName = SearchKey.From("Giải thuật") };
            db.Set<Tag>().Add(tagAlgo);
            await db.SaveChangesAsync();

            // 8 bài seed + 15 bài mới = 23 bài.
            for (var i = 1; i <= 15; i++)
            {
                var isRecursion = i == 7;
                var content = isRecursion ? "<p>Kỹ thuật đệ quy quay lui</p>" : $"<p>Nội dung bài số {i}</p>";
                var post = new Post
                {
                    AuthorId = 101,
                    Author = "An",
                    Title = $"Bài mới {i:00}",
                    Excerpt = $"Tóm tắt {i}",
                    Content = content,
                    CategoryId = isRecursion ? 2 : 1,
                    Status = PostStatus.Published,
                    PublishedAt = i <= 2 ? sameDate : sameDate.AddDays(i),
                    UpdatedAt = sameDate.AddDays(i),
                    Version = 1,
                    SearchTitle = SearchKey.From($"Bài mới {i:00}"),
                    SearchExcerpt = SearchKey.From($"Tóm tắt {i}"),
                    SearchContent = SearchKey.From(html.ExtractPlainText(content)),
                };
                db.Posts.Add(post);
                await db.SaveChangesAsync();
                if (isRecursion)
                {
                    recursionPostId = post.Id;
                    db.Set<PostTag>().Add(new PostTag { PostId = post.Id, TagId = tagAlgo.Id, Position = 1 });
                    await db.SaveChangesAsync();
                }
            }
        }

        using var client = host.CreateHttpsClient();

        var p1 = await client.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?page=1&pageSize=10");
        var p2 = await client.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?page=2&pageSize=10");
        var p3 = await client.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?page=3&pageSize=10");
        var p4 = await client.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?page=4&pageSize=10");

        Assert.Equal(23, p1!.TotalItems);
        Assert.Equal(3, p1.TotalPages);
        Assert.Equal(10, p1.Items.Count);
        Assert.Equal(10, p2!.Items.Count);
        Assert.Equal(3, p3!.Items.Count);
        Assert.Empty(p4!.Items);

        // Danh sách không chứa content hoặc Search*.
        var rawJson = await client.GetStringAsync("/api/posts?page=1&pageSize=5");
        using var doc = JsonDocument.Parse(rawJson);
        var firstItem = doc.RootElement.GetProperty("items")[0];
        Assert.False(firstItem.TryGetProperty("content", out _));
        Assert.False(firstItem.TryGetProperty("canReadFull", out _));
        Assert.False(firstItem.TryGetProperty("searchTitle", out _));

        // Tìm tiếng Việt "ĐỆ QUY" (chỉ xuất hiện trong nội dung) và lọc 2 tiêu chí.
        var found = await client.GetFromJsonAsync<PageResult<PostCardResponse>>(
            "/api/posts?search=%C4%90%E1%BB%86%20QUY&categoryId=2&tag=gi%E1%BA%A3i%20thu%E1%BA%ADt");
        Assert.Equal(1, found!.TotalItems);
        Assert.Equal(recursionPostId, found.Items[0].Id);

        // Query sai bị từ chối với 400.
        foreach (var bad in new[] { "page=0", "pageSize=51", "sortBy=secret", "sortOrder=sideways", "search=" + new string('a', 101) })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/posts?" + bad)).StatusCode);
        }
    }

    [Fact]
    public async Task B04_B08_Premium_access_boundary_search_leak_prevention_and_503_on_reader_failure()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();
        var html = new BlogHtmlService();

        int premiumPostId;
        await using (var db = host.OpenDb())
        {
            var body = "<p>Thuật toán bí mật KMP nâng cao</p>";
            var post = new Post
            {
                AuthorId = 201,
                Author = "Chi",
                Title = "Bài chuyên sâu",
                Excerpt = "Giới thiệu công khai",
                Content = body,
                CategoryId = 1,
                Status = PostStatus.Published,
                IsPremium = true,
                PublishedAt = BlogHost.DefaultUtc,
                UpdatedAt = BlogHost.DefaultUtc,
                Version = 1,
                SearchTitle = SearchKey.From("Bài chuyên sâu"),
                SearchExcerpt = SearchKey.From("Giới thiệu công khai"),
                SearchContent = SearchKey.From(html.ExtractPlainText(body)),
            };
            db.Posts.Add(post);
            await db.SaveChangesAsync();
            premiumPostId = post.Id;
        }

        // Guest: chỉ xem được preview, không tìm thấy từ khóa trong nội dung khóa.
        using var guest = host.CreateHttpsClient();
        host.PremiumReader.ResetCount();
        var guestDetailRes = await guest.GetAsync($"/api/posts/{premiumPostId}");
        Assert.Equal(HttpStatusCode.OK, guestDetailRes.StatusCode);
        Assert.Contains("no-store", guestDetailRes.Headers.CacheControl!.ToString());
        var guestDetail = await guestDetailRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.False(guestDetail!.CanReadFull);
        Assert.Null(guestDetail.Content);
        Assert.Equal(0, host.PremiumReader.CallCount); // Guest không gọi reader.

        var guestSearch = await guest.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?search=KMP");
        Assert.Equal(0, guestSearch!.TotalItems);

        // User 101 (không có gói): bị khóa toàn văn và không tìm được từ khóa nội dung Premium.
        using var user101 = await host.CreateLoggedInClientAsync("an@example.test");
        var detail101 = await user101.GetFromJsonAsync<PostResponse>($"/api/posts/{premiumPostId}");
        Assert.False(detail101!.CanReadFull);
        Assert.Null(detail101.Content);
        var search101 = await user101.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?search=KMP");
        Assert.Equal(0, search101!.TotalItems);

        // User 102 (có gói tới 2027-01-20T00:00:00Z): đặt Clock trước khi login để cookie/phiên hợp lệ qua mốc kiểm tra.
        host.Clock.UtcNowValue = new DateTime(2027, 1, 19, 23, 59, 59, DateTimeKind.Utc);
        using var user102 = await host.CreateLoggedInClientAsync("binh@example.test");
        var beforeExpiry = await user102.GetFromJsonAsync<PostResponse>($"/api/posts/{premiumPostId}");
        Assert.True(beforeExpiry!.CanReadFull);
        Assert.Contains("KMP", beforeExpiry.Content);
        var search102Before = await user102.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?search=KMP");
        Assert.Equal(1, search102Before!.TotalItems);

        // Đúng thời điểm hết hạn (2027-01-20T00:00:00Z): chỉ còn preview.
        host.Clock.UtcNowValue = new DateTime(2027, 1, 20, 0, 0, 0, DateTimeKind.Utc);
        var atExpiry = await user102.GetFromJsonAsync<PostResponse>($"/api/posts/{premiumPostId}");
        Assert.False(atExpiry!.CanReadFull);
        Assert.Null(atExpiry.Content);
        var search102AtExpiry = await user102.GetFromJsonAsync<PageResult<PostCardResponse>>("/api/posts?search=KMP");
        Assert.Equal(0, search102AtExpiry!.TotalItems);

        // Admin 201 (và tác giả): đọc được mà không phụ thuộc reader.
        host.Clock.UtcNowValue = BlogHost.DefaultUtc;
        host.PremiumReader.Handler = (_, _, _) => throw new InvalidOperationException("Reader down");
        using var admin201 = await host.CreateLoggedInClientAsync("chi@example.test", adminLogin: true);
        var adminDetail = await admin201.GetFromJsonAsync<PostResponse>($"/api/posts/{premiumPostId}");
        Assert.True(adminDetail!.CanReadFull);
        Assert.Contains("KMP", adminDetail.Content);

        // B08: Khi reader lỗi đối với user thường (101) → trả 503, không fallback mở quyền.
        using var user101Fresh = await host.CreateLoggedInClientAsync("an@example.test");
        var failRes = await user101Fresh.GetAsync($"/api/posts/{premiumPostId}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failRes.StatusCode);
        var failSearch = await user101Fresh.GetAsync("/api/posts?search=KMP");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failSearch.StatusCode);
    }
}
