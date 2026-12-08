// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimpleIdServer.IdServer.Helpers;

/// <summary>
/// Compare a redirect_uri with the redirection URLs registered by a client.
/// A registered URL is not a regular expression : it is compared character by character with the redirect_uri, except its wildcards.
/// The wildcards '*', '.*' and '(.*)' can be used :
/// - in the path, the query or the fragment : they match any characters.
/// - in the host : they match the characters of one DNS label (letters, digits and '-'), so 'https://*.example.com' never matches 'https://evil.com/.example.com'.
/// </summary>
public static class RedirectUriMatcher
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    public static bool IsAllowed(IEnumerable<string> registeredUrls, string redirectUri, bool isCaseSensitive)
        => registeredUrls != null && registeredUrls.Any(r => IsMatch(r, redirectUri, isCaseSensitive));

    public static bool IsMatch(string registeredUrl, string redirectUri, bool isCaseSensitive)
    {
        if (string.IsNullOrWhiteSpace(registeredUrl) || string.IsNullOrWhiteSpace(redirectUri)) return false;
        var comparison = isCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var pattern = registeredUrl.Replace("(.*)", "*").Replace(".*", "*");
        if (!pattern.Contains('*')) return string.Equals(registeredUrl, redirectUri, comparison);
        var schemeIndex = pattern.IndexOf("://", StringComparison.Ordinal);
        var authorityStart = schemeIndex < 0 ? 0 : schemeIndex + 3;
        var pathIndex = pattern.IndexOfAny(new[] { '/', '?', '#' }, authorityStart);
        var authority = pathIndex < 0 ? pattern : pattern.Substring(0, pathIndex);
        var path = pathIndex < 0 ? string.Empty : pattern.Substring(pathIndex);
        var regex = "^"
            + Regex.Escape(authority).Replace("\\*", "[a-zA-Z0-9-]*")
            + Regex.Escape(path).Replace("\\*", ".*")
            + "$";
        var options = RegexOptions.CultureInvariant | RegexOptions.Singleline | (isCaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            return Regex.IsMatch(redirectUri, regex, options, MatchTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
