using System.Net;
using System.Net.Sockets;
using UrlCrawler.Domain;

namespace UrlCrawler.Worker;

/// <summary>
/// Connect callback for <see cref="SocketsHttpHandler"/> that resolves the host itself, rejects any
/// non-public address and connects to the exact address it validated. Checking DNS before the request
/// and letting the handler resolve again would leave a DNS-rebinding window; this closes it.
/// </summary>
public static class SafeSocketConnector
{
    /// <summary>Creates the connect callback described on <see cref="SafeSocketConnector"/>.</summary>
    /// <param name="resolver">
    /// DNS resolver used for host names; IP literals are validated directly without a lookup.
    /// </param>
    /// <returns>
    /// A callback suitable for <see cref="SocketsHttpHandler.ConnectCallback"/> that connects to the
    /// first validated public address that accepts a connection.
    /// </returns>
    /// <remarks>
    /// The returned callback throws <see cref="InvalidOperationException"/> when the host resolves to
    /// no addresses or to any non-public address, and <see cref="HttpRequestException"/> when every
    /// validated address refuses the connection. Caller cancellation propagates as
    /// <see cref="OperationCanceledException"/>.
    /// </remarks>
    public static Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> Create(IHostResolver resolver) =>
        async (context, cancellationToken) =>
        {
            var host = context.DnsEndPoint.Host;
            var port = context.DnsEndPoint.Port;
            IReadOnlyList<IPAddress> addresses = IPAddress.TryParse(host, out var literal)
                ? [literal]
                : await resolver.ResolveAsync(host, cancellationToken);

            if (addresses.Count == 0 || addresses.Any(address => !PublicUrlPolicy.IsPublicAddress(address)))
                throw new InvalidOperationException("The URL resolves to a non-public address.");

            Exception? last = null;
            foreach (var address in addresses)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException exception)
                {
                    socket.Dispose();
                    last = exception;
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }

            throw new HttpRequestException("Unable to connect to the host.", last);
        };
}
