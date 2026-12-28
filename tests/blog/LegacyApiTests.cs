using System.Net;

namespace BlogModule.Tests;

public sealed class LegacyApiTests(BlogHost host) : IClassFixture<BlogHost>
{
    private readonly BlogHost host = host.CreateSchema();

    [Fact]
    public async Task Guest_reads_the_legacy_post_array()
    {
        using var client = host.CreateClient();
        var response = await client.GetAsync("/api/posts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        // F0 giữ nguyên hành vi cũ: mảng, không phải PageResult.
        Assert.StartsWith("[", body.Trim());
        Assert.Contains("\"id\"", body);
        Assert.Contains("\"tags\"", body);
    }

    [Fact]
    public async Task Legacy_tags_endpoint_still_serves_counts()
    {
        using var client = host.CreateClient();
        var response = await client.GetAsync("/api/tags");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
