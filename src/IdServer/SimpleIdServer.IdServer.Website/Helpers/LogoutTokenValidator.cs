// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using SimpleIdServer.OpenIdConnect;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SimpleIdServer.IdServer.Website.Helpers;

public interface ILogoutTokenValidator
{
    /// <summary>
    /// Validate the logout token received on the back-channel logout endpoint and return the identifier of the session to disconnect.
    /// Return null when the logout token is not valid.
    /// </summary>
    Task<string?> Validate(string logoutToken, CancellationToken cancellationToken);
}

/// <summary>
/// Validate the logout token as described in https://openid.net/specs/openid-connect-backchannel-1_0.html#Validation.
/// </summary>
public class LogoutTokenValidator : ILogoutTokenValidator
{
    public const string OidcScheme = "oidc";
    private const string BackchannelLogoutEvent = "http://schemas.openid.net/event/backchannel-logout";
    private static readonly Regex RealmRegex = new Regex("^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);
    private static readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> ConfigurationManagers = new ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>>();
    private readonly IOptionsMonitor<CustomOpenIdConnectOptions> _options;
    private readonly ILogger<LogoutTokenValidator> _logger;

    public LogoutTokenValidator(IOptionsMonitor<CustomOpenIdConnectOptions> options, ILogger<LogoutTokenValidator> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task<string?> Validate(string logoutToken, CancellationToken cancellationToken)
    {
        var options = _options.Get(OidcScheme);
        var handler = new JsonWebTokenHandler();
        if (!handler.CanReadToken(logoutToken)) return null;
        var unvalidatedToken = handler.ReadJsonWebToken(logoutToken);
        // The issuer must be the identity server configured for the website, the metadata are never downloaded from an other location.
        var issuer = unvalidatedToken.Issuer;
        if (!IsExpectedIssuer(issuer, options))
        {
            _logger.LogWarning("The logout token is not issued by the expected identity server");
            return null;
        }

        var configuration = await GetConfiguration(issuer, options, cancellationToken);
        var validationResult = await handler.ValidateTokenAsync(logoutToken, new TokenValidationParameters
        {
            ValidIssuer = issuer,
            ValidAudience = options.ClientId,
            IssuerSigningKeys = configuration.SigningKeys,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            RequireExpirationTime = false,
            ValidateLifetime = true
        });
        if (!validationResult.IsValid)
        {
            _logger.LogWarning("The logout token is not valid : {Message}", validationResult.Exception?.Message);
            return null;
        }

        var jwt = (JsonWebToken)validationResult.SecurityToken;
        if (jwt.TryGetPayloadValue<string>(JwtRegisteredClaimNames.Nonce, out _)) return null;
        if (!HasBackchannelLogoutEvent(jwt)) return null;
        if (!jwt.TryGetPayloadValue<string>(JwtRegisteredClaimNames.Sid, out var sessionId) || string.IsNullOrWhiteSpace(sessionId)) return null;
        return sessionId;
    }

    private static bool IsExpectedIssuer(string issuer, CustomOpenIdConnectOptions options)
    {
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(options.Authority)) return false;
        var authority = options.Authority.TrimEnd('/');
        if (!options.IsRealmEnabled) return issuer == authority;
        if (!issuer.StartsWith($"{authority}/", StringComparison.Ordinal)) return false;
        var realm = issuer.Substring(authority.Length + 1);
        return RealmRegex.IsMatch(realm);
    }

    private static bool HasBackchannelLogoutEvent(JsonWebToken jwt)
    {
        if (!jwt.TryGetPayloadValue<JsonElement>("events", out var events)) return false;
        if (events.ValueKind == JsonValueKind.String)
        {
            try
            {
                using var document = JsonDocument.Parse(events.GetString()!);
                return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(BackchannelLogoutEvent, out _);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return events.ValueKind == JsonValueKind.Object && events.TryGetProperty(BackchannelLogoutEvent, out _);
    }

    private static Task<OpenIdConnectConfiguration> GetConfiguration(string issuer, CustomOpenIdConnectOptions options, CancellationToken cancellationToken)
    {
        var metadataAddress = $"{issuer}/.well-known/openid-configuration";
        var configurationManager = ConfigurationManagers.GetOrAdd(metadataAddress, adr => new ConfigurationManager<OpenIdConnectConfiguration>(adr, new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever(options.Backchannel ?? new HttpClient())
        {
            RequireHttps = options.RequireHttpsMetadata
        }));
        return configurationManager.GetConfigurationAsync(cancellationToken);
    }
}
