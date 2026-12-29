using System.Net;
using System.Net.Http.Json;
using WebBlog.Api.Contracts;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class LegacyApiTests(BlogHost host) : IClassFixture<BlogHost>
{
    private readonly BlogHost host = host.CreateSchema();

    [Fact]
    public async Task Guest_reads_paginated_post_cards_without_content()
    {
        using var client = host.CreateHttpsClient();
        var response = await client.GetAsync("/api/posts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<PageResult<PostCardResponse>>();
        Assert.NotNull(page);
        Assert.Equal(8, page!.TotalItems);
        Assert.All(page.Items, item => Assert.NotEmpty(item.Tags));
    }

    [Fact]
    public async Task Tags_endpoint_serves_paginated_counts()
    {
        using var client = host.CreateHttpsClient();
        var response = await client.GetAsync("/api/tags");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<PageResult<TagSummaryDto>>();
        Assert.NotNull(page);
        Assert.Equal(21, page!.TotalItems);
    }
}
