// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace SimpleIdServer.IdServer.Middlewares;

/// <summary>
/// The certificate forwarded in an HTTP header is trusted only when the header is set by a trusted reverse proxy.
/// Otherwise, anyone could authenticate as a client with mutual TLS by sending its public certificate in the header.
/// The trusted reverse proxies are the ones configured in <see cref="ForwardedHeadersOptions.KnownProxies"/> and <see cref="ForwardedHeadersOptions.KnownIPNetworks"/> (loopback by default).
/// This middleware must be executed before the forwarded headers middleware, because the latter changes the remote IP address.
/// </summary>
public class TrustedCertificateForwardingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<TrustedCertificateForwardingMiddleware> _logger;

    public TrustedCertificateForwardingMiddleware(RequestDelegate next, ILogger<TrustedCertificateForwardingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IOptions<CertificateForwardingOptions> certificateForwardingOptions, IOptions<ForwardedHeadersOptions> forwardedHeadersOptions)
    {
        var headerName = certificateForwardingOptions.Value.CertificateHeader;
        if (!string.IsNullOrWhiteSpace(headerName)
            && context.Request.Headers.ContainsKey(headerName)
            && !IsTrustedProxy(context.Connection.RemoteIpAddress, forwardedHeadersOptions.Value))
        {
            _logger.LogWarning("The header {HeaderName} is ignored because it is not sent by a trusted proxy", headerName);
            context.Request.Headers.Remove(headerName);
        }

        await _next(context);
    }

    public static bool IsTrustedProxy(IPAddress remoteIpAddress, ForwardedHeadersOptions options)
    {
        if (remoteIpAddress == null) return false;
        if (remoteIpAddress.IsIPv4MappedToIPv6) remoteIpAddress = remoteIpAddress.MapToIPv4();
        if (options.KnownProxies.Any(p => p.Equals(remoteIpAddress) || (p.IsIPv4MappedToIPv6 && p.MapToIPv4().Equals(remoteIpAddress)))) return true;
        return options.KnownIPNetworks.Any(n => n.Contains(remoteIpAddress));
    }
}
