using System.Net;

namespace UrlCrawler.Domain;

/// <summary>
/// Resolves host names to IP addresses. An abstraction so the domain stays free of network I/O
/// and URL-policy tests do not depend on real DNS.
/// </summary>
public interface IHostResolver
{
    /// <summary>Resolves <paramref name="host"/> to all IP addresses DNS returns for it.</summary>
    /// <param name="host">The host name to resolve.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    /// <returns>The resolved addresses; empty when the host does not resolve.</returns>
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}
