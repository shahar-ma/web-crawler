using System.Net;
using System.Net.Sockets;

namespace UrlCrawler.Domain;

/// <summary>
/// Decides which URLs the crawler may fetch: absolute HTTP/HTTPS URLs whose hosts are
/// publicly routable. This is the SSRF guard shared by the API (input validation) and
/// the worker (fetch-time and connect-time checks).
/// </summary>
public static class PublicUrlPolicy
{
    /// <summary>
    /// Parses and validates a user-supplied URL without any DNS lookup: it must be an
    /// absolute HTTP or HTTPS URL, carry no embedded credentials, and not name a loopback
    /// or otherwise non-public host literal.
    /// </summary>
    /// <param name="value">The URL text to validate.</param>
    /// <param name="uri">The parsed URL when validation succeeds; otherwise <see langword="null"/>.</param>
    /// <param name="error">A user-readable reason when validation fails; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is an acceptable crawl target.</returns>
    public static bool TryParse(string? value, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(parsed.Host) ||
            !string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "Enter an absolute HTTP or HTTPS URL without embedded credentials.";
            return false;
        }

        if (parsed.IsLoopback || parsed.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(parsed.DnsSafeHost, out var address) && !IsPublicAddress(address)))
        {
            error = "The crawler only accepts publicly routable hosts.";
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>
    /// Rejects hosts that are, or resolve to, non-public addresses. This is a fast pre-check that
    /// yields a readable error; the connection itself is also validated at connect time (see the
    /// worker's SafeSocketConnector) to close the DNS-rebinding window between check and use.
    /// </summary>
    /// <param name="uri">The URL whose host must be publicly routable.</param>
    /// <param name="resolver">Resolver used to look up the host name.</param>
    /// <param name="cancellationToken">Cancels the DNS lookup.</param>
    /// <exception cref="InvalidOperationException">
    /// The host is, or resolves to, a non-public address, or does not resolve at all.
    /// </exception>
    public static async Task EnsurePublicHostAsync(
        Uri uri, IHostResolver resolver, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(uri.DnsSafeHost, out var literal))
        {
            if (!IsPublicAddress(literal))
                throw new InvalidOperationException("The URL resolves to a non-public address.");
            return;
        }

        var addresses = await resolver.ResolveAsync(uri.DnsSafeHost, cancellationToken);
        if (addresses.Count == 0 || addresses.Any(address => !IsPublicAddress(address)))
            throw new InvalidOperationException("The URL resolves to a non-public address.");
    }

    /// <summary>
    /// True when both URLs share scheme, host, and port. Decides whether a discovered
    /// link stays within the crawled origin.
    /// </summary>
    /// <param name="root">The crawl's root URL.</param>
    /// <param name="candidate">The URL being compared with <paramref name="root"/>.</param>
    /// <returns><see langword="true"/> when the URLs are same-origin.</returns>
    public static bool IsSameOrigin(Uri root, Uri candidate) =>
        string.Equals(root.Scheme, candidate.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(root.Host, candidate.Host, StringComparison.OrdinalIgnoreCase) &&
        root.Port == candidate.Port;

    /// <summary>
    /// True when both URLs point at the same site, ignoring scheme, port and a leading "www.".
    /// Decides whether a redirect may be followed (http to https, apex to www, ...).
    /// </summary>
    /// <param name="first">The first URL.</param>
    /// <param name="second">The URL being compared with <paramref name="first"/>.</param>
    /// <returns><see langword="true"/> when the URLs are on the same site.</returns>
    public static bool IsSameSite(Uri first, Uri second) =>
        string.Equals(StripWww(first.IdnHost), StripWww(second.IdnHost), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the canonical form of <paramref name="uri"/> used for storage and
    /// deduplication: fragment removed and the default port for the scheme dropped.
    /// </summary>
    /// <param name="uri">The URL to normalize.</param>
    /// <returns>The normalized absolute URL.</returns>
    public static string Normalize(Uri uri)
    {
        var builder = new UriBuilder(uri) { Fragment = string.Empty };
        if ((builder.Scheme == Uri.UriSchemeHttp && builder.Port == 80) ||
            (builder.Scheme == Uri.UriSchemeHttps && builder.Port == 443))
            builder.Port = -1;
        return builder.Uri.AbsoluteUri;
    }

    /// <summary>
    /// True when <paramref name="address"/> is a publicly routable unicast address:
    /// not loopback, private, link-local, multicast, reserved, or documentation space.
    /// IPv4-mapped IPv6 addresses are judged by their IPv4 form, and transition
    /// mechanisms that embed an IPv4 address (6to4, NAT64) by the embedded address.
    /// </summary>
    /// <param name="address">The address to classify.</param>
    /// <returns><see langword="true"/> when the address is public.</returns>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            return IsPublicAddress(address.MapToIPv4());
        if (IsNonPublicAddress(address))
            return false;

        var bytes = address.GetAddressBytes();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetworkV6 => IsPublicIpv6Address(bytes),
            AddressFamily.InterNetwork => IsPublicIpv4Address(bytes),
            _ => false
        };
    }

    private static string StripWww(string host) =>
        host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    private static bool IsNonPublicAddress(IPAddress address) =>
        IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) ||
        address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal ||
        address.IsIPv6Multicast || address.IsIPv6SiteLocal;

    private static bool IsPublicIpv6Address(byte[] bytes)
    {
        if ((bytes[0] & 0xFE) == 0xFC)                                    // fc00::/7 unique local
            return false;
        if (IsZero(bytes, 0, 12))                                         // ::/96 unspecified, IPv4-compatible
            return false;
        if (bytes[0] == 0x01 && bytes[1] == 0x00 && IsZero(bytes, 2, 6))  // 100::/64 discard-only
            return false;
        if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8) // 2001:db8::/32 documentation
            return false;
        if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x00) // 2001::/32 Teredo
            return false;
        if (bytes[0] == 0x20 && bytes[1] == 0x02)                         // 2002::/16 6to4 embeds an IPv4 address
            return IsPublicIpv4Address([bytes[2], bytes[3], bytes[4], bytes[5]]);
        if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B && IsZero(bytes, 4, 8))
            return IsPublicIpv4Address([bytes[12], bytes[13], bytes[14], bytes[15]]); // 64:ff9b::/96 NAT64
        return true;
    }

    private static bool IsZero(byte[] bytes, int start, int count)
    {
        for (var index = start; index < start + count; index++)
        {
            if (bytes[index] != 0)
                return false;
        }
        return true;
    }

    private static bool IsPublicIpv4Address(byte[] bytes) =>
        !IsPrivateIpv4Address(bytes) && !IsReservedIpv4Address(bytes) && bytes[0] < 224;

    private static bool IsPrivateIpv4Address(byte[] bytes) =>
        bytes[0] is 0 or 10 or 127 ||
        (bytes[0] == 100 && (bytes[1] & 0xC0) == 64) ||
        (bytes[0] == 169 && bytes[1] == 254) ||
        (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
        (bytes[0] == 192 && bytes[1] == 168);

    private static bool IsReservedIpv4Address(byte[] bytes) =>
        (bytes[0] == 192 && bytes[1] == 0 && bytes[2] is 0 or 2) ||
        (bytes[0] == 198 && bytes[1] is 18 or 19) ||
        (bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100) ||
        (bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113);
}
