using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using ArangoDBNetStandard.Transport.Http;

namespace ValuePulse.Backend.Repository.Graph
{
    /// <summary>
    /// The HTTP transport to the (remote, shared) ArangoDB. A pooled connection that the network dropped silently made
    /// the next request hang until the OS gave up (over a minute; the product list failed that way). So connections
    /// are retired when idle, recycled regularly, probed with TCP keep-alives, and every call has a time limit.
    /// </summary>
    public static class ArangoTransport
    {
        /// <summary>TCP keep-alive probes (15 s idle, every 5 s, 3 tries); skipped where the platform lacks an option.</summary>
        private static void TryKeepAlive(Socket socket)
        {
            try { socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch { return; }
            try { socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 15); } catch { }
            try { socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5); } catch { }
            try { socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3); } catch { }
        }

        public static HttpApiTransport Create(string serverUrl, string dbName, string username, string password)
        {
            var handler = new SocketsHttpHandler
            {
                // a connection idle this long is closed rather than reused (the network may have dropped it)
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                // and none lives forever (picks up DNS / load balancer changes too)
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(10),
                // TCP keep-alive probes find a dead connection in seconds, not minutes
                ConnectCallback = async (context, ct) =>
                {
                    // one fresh socket per address: on macOS a socket can't be reused after a failed attempt (IPv6 first)
                    var addresses = await System.Net.Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct).ConfigureAwait(false);
                    Exception? last = null;
                    foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
                    {
                        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            TryKeepAlive(socket);
                            await socket.ConnectAsync(new System.Net.IPEndPoint(address, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch (Exception ex)
                        {
                            last = ex;
                            socket.Dispose();
                        }
                    }
                    throw last ?? new SocketException((int)SocketError.HostNotFound);
                },
            };
            var host = serverUrl.EndsWith("/") ? serverUrl : serverUrl + "/";
            var client = new HttpClient(handler)
            {
                BaseAddress = new Uri(new Uri(host), "_db/" + dbName + "/"),
                // long AQL (quality runs, graph walks) still fits; a stuck call fails instead of hanging
                Timeout = TimeSpan.FromSeconds(120),
            };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
            return new HttpApiTransport(client, HttpContentType.Json);
        }
    }
}
