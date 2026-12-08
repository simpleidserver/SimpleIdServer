// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using System.Net;
using System.Net.Sockets;

namespace SimpleIdServer.IdServer.Helpers
{
    /// <summary>
    /// Send HTTP requests to URLs chosen by an external party (for example an anonymous client) without exposing the internal network (server-side request forgery).
    /// </summary>
    public static class PublicNetwork
    {
        /// <summary>
        /// Return true when the IP address is routable on internet (not loopback, private, link-local, carrier-grade NAT, multicast etc.).
        /// </summary>
        public static bool IsPublic(IPAddress? address)
        {
            if (address == null) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            if (IPAddress.IsLoopback(address)) return false;
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = address.GetAddressBytes();
                return !(bytes[0] == 0
                    || bytes[0] == 10
                    || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                    || bytes[0] == 127
                    || (bytes[0] == 169 && bytes[1] == 254)
                    || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                    || (bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 0)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || (bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19))
                    || bytes[0] >= 224);
            }

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = address.GetAddressBytes();
                // 64:ff9b::/96 (NAT64) and 2002::/16 (6to4) embed an IPv4 address.
                if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b) return IsPublic(new IPAddress(bytes.Skip(12).ToArray()));
                if (bytes[0] == 0x20 && bytes[1] == 0x02) return IsPublic(new IPAddress(bytes.Skip(2).Take(4).ToArray()));
                return !(address.Equals(IPAddress.IPv6Any)
                    || address.IsIPv6LinkLocal
                    || address.IsIPv6SiteLocal
                    || address.IsIPv6UniqueLocal
                    || address.IsIPv6Multicast);
            }

            return false;
        }

        /// <summary>
        /// Return true when all the IP addresses of the host are public.
        /// </summary>
        public static async Task<bool> IsPublic(string host, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            if (IPAddress.TryParse(host, out var ipAddress)) return IsPublic(ipAddress);
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
                return addresses.Any() && addresses.All(IsPublic);
            }
            catch (SocketException)
            {
                return false;
            }
        }

        /// <summary>
        /// Build an HTTP client which connects only to public IP addresses.
        /// The IP address is checked when the connection is established, so a DNS record modified after a first check cannot redirect the request to the internal network.
        /// The redirections are not followed.
        /// </summary>
        public static HttpClient CreateHttpClient(TimeSpan? timeout = null, long maxResponseContentBufferSize = 1024 * 1024)
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = async (context, cancellationToken) =>
                {
                    var host = context.DnsEndPoint.Host;
                    var addresses = IPAddress.TryParse(host, out var ipAddress) ? new[] { ipAddress } : await Dns.GetHostAddressesAsync(host, cancellationToken);
                    if (!addresses.Any() || !addresses.All(IsPublic)) throw new HttpRequestException($"the host {host} is not reachable on a public network");
                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }
            };
            return new HttpClient(handler)
            {
                Timeout = timeout ?? TimeSpan.FromSeconds(10),
                MaxResponseContentBufferSize = maxResponseContentBufferSize
            };
        }
    }
}
