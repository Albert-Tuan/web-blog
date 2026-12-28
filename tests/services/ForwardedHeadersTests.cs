using System.Net;
using WebBlog.Api.Modules.Services;

namespace Services.Tests;

/// <summary>Proxy tin cậy: header X-Forwarded-Proto từ loopback được áp dụng để khôi phục HTTPS.</summary>
public sealed class ForwardedHeadersTests : IAsyncLifetime
{
    private readonly ServicesApp app = new(trustedProxy: true);

    public Task InitializeAsync() => app.InitializeAsync();
    public Task DisposeAsync() => app.DisposeAsync();

    [Fact]
    public async Task Trusted_proxy_restores_https_scheme_from_forwarded_header()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, ServicesModule.HealthLivePath);
        request.Headers.Add("X-Forwarded-Proto", "https");
        var response = await app.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https", app.ObservedScheme);
    }

    [Fact]
    public async Task Forwarded_header_is_ignored_when_the_proxy_is_not_trusted()
    {
        await using var untrusted = new ServicesApp(trustedProxy: false);
        await untrusted.InitializeAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, ServicesModule.HealthLivePath);
        request.Headers.Add("X-Forwarded-Proto", "https");
        var response = await untrusted.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("http", untrusted.ObservedScheme);
    }
}
