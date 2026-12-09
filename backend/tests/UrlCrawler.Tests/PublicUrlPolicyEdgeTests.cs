using System.Net;
using UrlCrawler.Domain;

namespace UrlCrawler.Tests;

public sealed class PublicUrlPolicyEdgeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://0.0.0.0/")]
    [InlineData("http://169.254.1.1/")]
    [InlineData("http://172.31.0.1/")]
    [InlineData("http://100.64.0.1/")]
    [InlineData("http://192.0.2.1/")]
    [InlineData("http://198.19.1.1/")]
    [InlineData("http://203.0.113.1/")]
    [InlineData("http://224.0.0.1/")]
    [InlineData("http://[fc00::1]/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]
    [InlineData("http://[64:ff9b::7f00:1]/")]        // NAT64 wrapping 127.0.0.1
    [InlineData("http://[2002:c0a8:101::1]/")]       // 6to4 wrapping 192.168.1.1
    [InlineData("http://[2001:db8::1]/")]            // documentation range
    [InlineData("http://[2001:0:4136:e378:8000:63bf:3fff:fdd2]/")] // Teredo
    [InlineData("http://[::a00:1]/")]                // IPv4-compatible 10.0.0.1
    public void TryParse_rejects_invalid_or_reserved_addresses(string? value)
    {
        Assert.False(PublicUrlPolicy.TryParse(value, out var uri, out var error));
        Assert.Null(uri);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("http://8.8.8.8/")]
    [InlineData("http://[2606:4700:4700::1111]/")]
    [InlineData("http://[64:ff9b::808:808]/")]       // NAT64 wrapping 8.8.8.8
    [InlineData("http://[2002:808:808::1]/")]        // 6to4 wrapping 8.8.8.8
    public void TryParse_accepts_public_addresses(string value)
    {
        Assert.True(PublicUrlPolicy.TryParse(value, out var uri, out var error));
        Assert.NotNull(uri);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("http://8.8.8.8/")]
    [InlineData("http://1.1.1.1/")]
    [InlineData("http://[2001:4860:4860::8888]/")]
    public async Task EnsurePublicHostAsync_accepts_public_ip_addresses(string value)
    {
        await AssertPublicHostCreated(new Uri(value), new StubResolver());
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[::ffff:10.0.0.1]/")]
    public async Task EnsurePublicHostAsync_rejects_non_public_ip_addresses(string value)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PublicUrlPolicy.EnsurePublicHostAsync(new Uri(value), new StubResolver(), CancellationToken.None));
    }

    [Fact]
    public async Task EnsurePublicHostAsync_rejects_names_resolving_to_private_addresses()
    {
        var resolver = new StubResolver(IPAddress.Parse("10.0.0.5"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PublicUrlPolicy.EnsurePublicHostAsync(new Uri("http://internal.example/"), resolver, CancellationToken.None));
    }

    [Fact]
    public async Task EnsurePublicHostAsync_rejects_names_with_any_private_or_no_address()
    {
        var mixed = new StubResolver(IPAddress.Parse("8.8.8.8"), IPAddress.Parse("192.168.0.9"));
        var none = new StubResolver();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PublicUrlPolicy.EnsurePublicHostAsync(new Uri("http://mixed.example/"), mixed, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PublicUrlPolicy.EnsurePublicHostAsync(new Uri("http://nothing.example/"), none, CancellationToken.None));
    }

    [Fact]
    public async Task EnsurePublicHostAsync_accepts_names_resolving_only_to_public_addresses()
    {
        var resolver = new StubResolver(IPAddress.Parse("8.8.8.8"), IPAddress.Parse("2606:4700:4700::1111"));
        await AssertPublicHostCreated(new Uri("http://public.example/"), resolver);
    }

    [Fact]
    public void Normalize_removes_default_http_port_and_preserves_non_default_port()
    {
        Assert.Equal("http://example.com/path", PublicUrlPolicy.Normalize(new Uri("http://example.com:80/path#fragment")));
        Assert.Equal("https://example.com:8443/path", PublicUrlPolicy.Normalize(new Uri("https://example.com:8443/path")));
    }

    [Fact]
    public void IsSameOrigin_ignores_host_and_scheme_casing()
    {
        Assert.True(PublicUrlPolicy.IsSameOrigin(new Uri("https://EXAMPLE.com"), new Uri("HTTPS://example.COM/next")));
    }

    [Theory]
    [InlineData("http://example.com/", "https://example.com:8443/x", true)]
    [InlineData("https://example.com/", "https://www.example.com/", true)]
    [InlineData("https://www.example.com/", "https://example.com/", true)]
    [InlineData("https://example.com/", "https://example.org/", false)]
    [InlineData("https://example.com/", "https://evil.example.com/", false)]
    public void IsSameSite_ignores_scheme_port_and_leading_www(string first, string second, bool expected)
    {
        Assert.Equal(expected, PublicUrlPolicy.IsSameSite(new Uri(first), new Uri(second)));
    }

    private static async Task AssertPublicHostCreated(Uri uri, IHostResolver resolver)
    {
        Task publicHostCreated = PublicUrlPolicy.EnsurePublicHostAsync(uri, resolver, CancellationToken.None);
        await publicHostCreated;
        Assert.True(publicHostCreated.IsCompletedSuccessfully);
    }
}
