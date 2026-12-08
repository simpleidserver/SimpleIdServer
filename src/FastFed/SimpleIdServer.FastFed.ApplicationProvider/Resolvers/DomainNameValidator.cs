// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using SimpleIdServer.IdServer.Helpers;
using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleIdServer.FastFed.ApplicationProvider.Resolvers;

/// <summary>
/// Validate the domains received from the end-users before sending them an HTTP request.
/// Without this validation, the application provider could be used to send requests to its internal network (server-side request forgery).
/// </summary>
public static class DomainNameValidator
{
    private static readonly Regex PublicDomainRegex = new Regex("^(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.)+[a-z]{2,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Check the domain is a host name, optionally followed by a port when <paramref name="allowPrivateNetworks"/> is true, without path, query or fragment.
    /// </summary>
    public static bool IsValid(string domain, bool allowPrivateNetworks)
    {
        if (string.IsNullOrWhiteSpace(domain)) return false;
        if (!Uri.TryCreate($"https://{domain}/", UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Authority, domain, StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (allowPrivateNetworks) return true;
        return uri.IsDefaultPort && uri.HostNameType == UriHostNameType.Dns && PublicDomainRegex.IsMatch(uri.Host);
    }

    /// <summary>
    /// Check all the IP addresses of the domain are public.
    /// </summary>
    public static Task<bool> IsPublic(string domain, CancellationToken cancellationToken) => PublicNetwork.IsPublic(domain, cancellationToken);
}
