using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Data;

public static class SeedPosts
{
    private sealed record SeedDefinition(
        int Id, string Title, string Excerpt, string Content, DateTime PublishedAt, string[] Tags);

    private static readonly SeedDefinition[] Definitions =
    [
        new(1, "Ngày đầu tiên với React.js",
            "Hôm nay tôi bắt đầu hành trình học React. Component, JSX, state... bao nhiêu thứ mới lạ!",
            "<p>Hôm nay là ngày đầu tiên tôi bắt đầu học React.js, và tôi đã học được rất nhiều thứ!</p>\n      \n      <h3>1. Component là gì?</h3>\n      <p>Component là một khối UI có thể tái sử dụng. Giống như một \"viên gạch\" để xây dựng giao diện. Mỗi component có thể chứa logic riêng và giao diện riêng.</p>\n      \n      <h3>2. JSX - Kết hợp JS và HTML</h3>\n      <p>JSX cho phép chúng ta viết HTML trong JavaScript. Trông có vẻ lạ lúc đầu, nhưng sau đó tôi nhận ra nó rất tiện lợi!</p>\n      \n      <h3>3. State và Props</h3>\n      <p>State là dữ liệu nội bộ của component, còn Props là dữ liệu được truyền vào từ bên ngoài. Hiểu được sự khác nhau này là chìa khóa để học React.</p>\n      \n      <h3>Kết luận</h3>\n      <p>Ngày đầu tiên với React khá thú vị. Tôi đã tạo được component đầu tiên và hiểu được cách React quản lý giao diện. Looking forward to learning more!</p>",
            new DateTime(2024, 10, 15, 0, 0, 0, DateTimeKind.Utc), ["React", "JavaScript", "Cơ bản"]),
        new(2, "CSS Flexbox không khó như bạn nghĩ",
            "Sau nhiều ngày vật lộn với float và grid, cuối cùng tôi cũng hiểu Flexbox rồi! Chia sẻ cách tôi học nó.",
            "<p>Nội dung chi tiết về Flexbox...</p>",
            new DateTime(2024, 10, 18, 0, 0, 0, DateTimeKind.Utc), ["CSS", "Flexbox", "Layout"]),
        new(3, "Git & GitHub cho người mới bắt đầu",
            "Commit, push, pull, merge... Tưởng khó hoá ra dễ! Ghi chú lại những lệnh Git cơ bản tôi hay dùng.",
            "<p>Nội dung chi tiết về Git...</p>",
            new DateTime(2024, 10, 22, 0, 0, 0, DateTimeKind.Utc), ["Git", "GitHub", "Version Control"]),
        new(4, "Tự xây blog cá nhân với React",
            "Để ôn lại kiến thức, tôi quyết định làm một blog cá nhân. Và đây là nhật ký hành trình!",
            "<p>Nội dung chi tiết về project blog...</p>",
            new DateTime(2024, 10, 25, 0, 0, 0, DateTimeKind.Utc), ["Project", "React", "Blog"]),
        new(5, "Học JavaScript qua 5 trò chơi nhỏ",
            "Không có gì thú vị hơn việc học code qua game! Giới thiệu 5 trang web giúp học JS một cách vui vẻ.",
            "<p>Nội dung chi tiết về games...</p>",
            new DateTime(2024, 10, 28, 0, 0, 0, DateTimeKind.Utc), ["JavaScript", "Game", "Học tập"]),
        new(6, "Async/Await là gì vậy?",
            "Callback, Promise, Async/Await - trời ơi sao JavaScript có nhiều cách xử lý bất đồng bộ thế!",
            "<p>Nội dung chi tiết về Async/Await...</p>",
            new DateTime(2024, 11, 1, 0, 0, 0, DateTimeKind.Utc), ["JavaScript", "Async", "Nâng cao"]),
        new(7, "Tìm hiểu về API và RESTful",
            "GET, POST, PUT, DELETE - những HTTP methods cơ bản mà developer nào cũng cần biết.",
            "<p>Nội dung chi tiết về API...</p>",
            new DateTime(2024, 11, 5, 0, 0, 0, DateTimeKind.Utc), ["API", "REST", "Backend"]),
        new(8, "5 VS Code extensions giúp tôi code nhanh hơn",
            "Những extension không thể thiếu cho React developer: Prettier, ESLint, Auto Rename Tag...",
            "<p>Nội dung chi tiết về VS Code extensions...</p>",
            new DateTime(2024, 11, 10, 0, 0, 0, DateTimeKind.Utc), ["VS Code", "Tools", "Productivity"]),
    ];

    public static Post[] All { get; } = BuildPosts();
    public static Tag[] SeedTags { get; } = BuildTagsAndLinks().Tags;
    public static PostTag[] SeedPostTags { get; } = BuildTagsAndLinks().Links;

    private static Post[] BuildPosts() => Definitions.Select(d => new Post
    {
        Id = d.Id,
        AuthorId = null,
        Title = d.Title,
        Excerpt = d.Excerpt,
        Content = d.Content,
        Author = "Albert Tuan",
        PublishedAt = d.PublishedAt,
        CategoryId = Category.UncategorizedId,
        Status = PostStatus.Published,
        IsPremium = false,
        ThumbnailUrl = null,
        SearchTitle = SearchKey.From(d.Title),
        SearchExcerpt = SearchKey.From(d.Excerpt),
        SearchContent = SearchKey.From(BlogHtmlService.ExtractPlainTextStatic(d.Content)),
        UpdatedAt = d.PublishedAt,
        DeletedAt = null,
        Version = 1,
    }).ToArray();

    private static (Tag[] Tags, PostTag[] Links) BuildTagsAndLinks()
    {
        var tags = new List<Tag>();
        var links = new List<PostTag>();
        var byKey = new Dictionary<string, Tag>(StringComparer.Ordinal);

        foreach (var def in Definitions)
        {
            for (var i = 0; i < def.Tags.Length; i++)
            {
                var name = def.Tags[i].Trim();
                var key = SearchKey.From(name);
                if (!byKey.TryGetValue(key, out var tag))
                {
                    tag = new Tag { Id = tags.Count + 1, Name = name, NormalizedName = key };
                    byKey[key] = tag;
                    tags.Add(tag);
                }
                links.Add(new PostTag { PostId = def.Id, TagId = tag.Id, Position = i + 1 });
            }
        }

        return (tags.ToArray(), links.ToArray());
    }
}
