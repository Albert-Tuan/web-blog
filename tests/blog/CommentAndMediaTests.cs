using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using WebBlog.Api.Contracts;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class CommentAndMediaTests
{
    private static readonly byte[] MinimalValidPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    ];

    [Fact]
    public async Task B05_Comments_permissions_hidden_post_handling_and_admin_moderation()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();
        using var guest = host.CreateHttpsClient();
        using var an = await host.CreateLoggedInClientAsync("an@example.test");
        using var binh = await host.CreateLoggedInClientAsync("binh@example.test");
        using var chi = await host.CreateLoggedInClientAsync("chi@example.test", adminLogin: true);

        // Khách không được đăng bình luận.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await BlogHost.SendCsrfAsync(guest, HttpMethod.Post, "/api/posts/1/comments", new { body = "Chào" })).StatusCode);

        // An đăng bình luận trên bài miễn phí #1.
        var cRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts/1/comments",
            new { body = "Bài viết rất hay!" });
        Assert.Equal(HttpStatusCode.Created, cRes.StatusCode);
        var comment = await cRes.Content.ReadFromJsonAsync<CommentDto>();
        Assert.Equal("An", comment!.AuthorName);

        // Khách xem được bình luận bài miễn phí; Bình không sửa/xóa được bình luận của An.
        var publicList = await guest.GetFromJsonAsync<PageResult<CommentDto>>("/api/posts/1/comments?search=HAY");
        Assert.Equal(1, publicList!.TotalItems);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await BlogHost.SendCsrfAsync(binh, HttpMethod.Put, $"/api/comments/{comment.Id}",
                new { body = "Sửa trộm", version = comment.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await BlogHost.SendCsrfAsync(binh, HttpMethod.Delete, $"/api/comments/{comment.Id}?version={comment.Version}")).StatusCode);

        // Admin Chi không sửa bình luận của An nhưng xóa được; trước khi xóa thử ẩn bài #1.
        var post1 = await chi.GetFromJsonAsync<PostResponse>("/api/admin/posts/1");
        await BlogHost.SendCsrfAsync(chi, HttpMethod.Put, "/api/admin/posts/1/visibility",
            new { hidden = true, version = post1!.Version });

        // Bài ẩn → bình luận công khai trả 404, nhưng admin comments vẫn quản lý được!
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/api/posts/1/comments")).StatusCode);
        var adminComments = await chi.GetFromJsonAsync<PageResult<CommentDto>>("/api/admin/comments?postId=1");
        Assert.Equal(1, adminComments!.TotalItems);

        Assert.Equal(HttpStatusCode.NoContent,
            (await BlogHost.SendCsrfAsync(chi, HttpMethod.Delete, $"/api/comments/{comment.Id}?version={comment.Version}")).StatusCode);
        var afterDelete = await chi.GetFromJsonAsync<PageResult<CommentDto>>("/api/admin/comments?postId=1");
        Assert.Equal(0, afterDelete!.TotalItems);
    }

    [Fact]
    public async Task B07_Html_allowlist_sanitization_and_media_image_upload_validation()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();
        using var an = await host.CreateLoggedInClientAsync("an@example.test");
        using var guest = host.CreateHttpsClient();

        // Upload ảnh PNG hợp lệ qua CSRF.
        var csrf = await an.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(MinimalValidPng);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(fileContent, "file", "../../evil.png");

        var uploadReq = new HttpRequestMessage(HttpMethod.Post, "/api/media/images") { Content = form };
        uploadReq.Headers.Add("X-CSRF-TOKEN", csrf!["token"]);
        var uploadRes = await an.SendAsync(uploadReq);
        Assert.Equal(HttpStatusCode.Created, uploadRes.StatusCode);
        var uploaded = await uploadRes.Content.ReadFromJsonAsync<MediaUploadResponse>();
        Assert.StartsWith("/api/media/images/", uploaded!.Url);
        Assert.DoesNotContain("evil", uploaded.Url);
        Assert.True(File.Exists(Path.Combine(host.MediaRootPath, uploaded.Id)));

        var getImg = await guest.GetAsync(uploaded.Url);
        Assert.Equal(HttpStatusCode.OK, getImg.StatusCode);
        Assert.Equal("image/png", getImg.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", string.Join(",", getImg.Headers.GetValues("X-Content-Type-Options")));

        // Từ chối SVG và file giả mạo hoặc quá 3 MiB.
        foreach (var badBytes in new[]
        {
            Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"),
            new byte[(3 * 1024 * 1024) + 10],
        })
        {
            var csrf2 = await an.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
            using var badForm = new MultipartFormDataContent();
            badForm.Add(new ByteArrayContent(badBytes), "file", "bad.png");
            var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/media/images") { Content = badForm };
            badReq.Headers.Add("X-CSRF-TOKEN", csrf2!["token"]);
            Assert.Equal(HttpStatusCode.BadRequest, (await an.SendAsync(badReq)).StatusCode);
        }

        // Lưu bài có bảng, code C#, ký tự < >, ảnh upload (URL tuyệt đối tự chuyển về tương đối) và HTML ngoài allowlist.
        var dirtyHtml =
            $"<h2>Ví dụ</h2><script>alert(1)</script><iframe src='https://evil.test'></iframe>" +
            $"<p style='color:red' onclick='alert(2)'>Xin chào &lt;Dev&gt;</p>" +
            $"<pre class='language-csharp malicious'><code class='language-csharp'>if (a &lt; b) {{}}</code></pre>" +
            $"<table><thead><tr><th scope='col'>Tên</th></tr></thead><tbody><tr><td>OK</td></tr></tbody></table>" +
            $"<img src='http://localhost:5173{uploaded.Url}' alt='Minh họa' onerror='alert(3)' />" +
            $"<img src='data:image/svg+xml;base64,PHN2Zz4=' alt='bad' />" +
            $"<a href='javascript:alert(4)'>Xấu</a> <a href='https://learn.microsoft.com' target='_blank'>Tốt</a>";

        var saveRes = await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
        {
            title = "Bài có code và ảnh",
            excerpt = "Kiểm tra B07",
            content = dirtyHtml,
            categoryId = 1,
            tags = new[] { "C#" },
            status = "Published"
        });
        Assert.Equal(HttpStatusCode.Created, saveRes.StatusCode);
        var saved = await saveRes.Content.ReadFromJsonAsync<PostResponse>();
        Assert.DoesNotContain("<script", saved!.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", saved.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", saved.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", saved.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:image", saved.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=", saved.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("malicious", saved.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("class=\"language-csharp\"", saved.Content);
        Assert.Contains($"src=\"{uploaded.Url}\"", saved.Content);
        Assert.DoesNotContain("http://localhost:5173", saved.Content);
        Assert.Contains("<table>", saved.Content);

        // Từ chối nội dung trống sau khi lọc HTML.
        var emptyAfterSanitize = await BlogHost.SendCsrfAsync(an, HttpMethod.Post, "/api/posts", new
        {
            title = "Rỗng sau lọc",
            excerpt = "e",
            content = "<script>alert(1)</script><iframe src='https://x'></iframe>",
            categoryId = 1,
            tags = Array.Empty<string>(),
            status = "Draft"
        });
        Assert.Equal(HttpStatusCode.BadRequest, emptyAfterSanitize.StatusCode);
    }
}
