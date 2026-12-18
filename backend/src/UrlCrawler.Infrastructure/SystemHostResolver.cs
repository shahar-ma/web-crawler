using System.Net;
using UrlCrawler.Domain;

namespace UrlCrawler.Infrastructure;

/// <summary>Production <see cref="IHostResolver"/> backed by the operating system's DNS resolver.</summary>
public sealed class SystemHostResolver : IHostResolver
{
    /// <summary>Resolves <paramref name="host"/> to IP addresses via DNS.</summary>
    /// <param name="host">Host name (or IP literal) to resolve.</param>
    /// <param name="cancellationToken">Cancels the DNS lookup.</param>
    /// <returns>The addresses returned by DNS, in resolver order.</returns>
    /// <exception cref="System.Net.Sockets.SocketException">The host could not be resolved.</exception>
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        await Dns.GetHostAddressesAsync(host, cancellationToken);
}
