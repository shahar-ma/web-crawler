using System.Net;

namespace UrlCrawler.Domain;

/// <summary>
/// Resolves host names to IP addresses. An abstraction so the domain stays free of network I/O
/// and URL-policy tests do not depend on real DNS.
/// </summary>
public interface IHostResolver
{
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}
