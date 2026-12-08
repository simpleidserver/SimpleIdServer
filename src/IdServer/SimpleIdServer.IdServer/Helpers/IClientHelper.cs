// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SimpleIdServer.IdServer.Domains;
using SimpleIdServer.IdServer.Exceptions;
using SimpleIdServer.IdServer.Options;
using SimpleIdServer.IdServer.Resources;
using SimpleIdServer.IdServer.Stores;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleIdServer.IdServer.Helpers;

public interface IClientHelper
{
    Task<IEnumerable<string>> GetRedirectionUrls(Client client, CancellationToken cancellationToken);
    Task<IEnumerable<string>> GetSectorIdentifierUrls(Client client, CancellationToken cancellationToken);
    Task<JsonWebKey> ResolveJsonWebKey(Client client, string kid, CancellationToken cancellationToken);
    Task<IEnumerable<JsonWebKey>> ResolveJsonWebKeys(Client client, CancellationToken cancellationToken);
    Task<IEnumerable<JsonWebKey>> ResolveJsonWebKeys(string jwksUri, CancellationToken cancellationToken);
    bool IsNonPreRegisteredRelyingParty(string clientId);
    Task<Client> ResolveClient(string realm, string clientId, CancellationToken cancellationToken);
    Task<Client> ResolveSelfDeclaredClient(JsonObject request, CancellationToken cancellationToken);
}

public class StandardClientHelper : IClientHelper
{
    private readonly Helpers.IHttpClientFactory _httpClientFactory;
    private readonly IClientRepository _clientRepository;
    private readonly bool _allowPrivateNetworkClientMetadataUri;

    public StandardClientHelper(
        Helpers.IHttpClientFactory httpClientFactory,
        IClientRepository clientRepository) : this(httpClientFactory, clientRepository, null)
    {
    }

    public StandardClientHelper(
        Helpers.IHttpClientFactory httpClientFactory,
        IClientRepository clientRepository,
        IOptions<IdServerHostOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _clientRepository = clientRepository;
        _allowPrivateNetworkClientMetadataUri = options?.Value?.AllowPrivateNetworkClientMetadataUri ?? false;
    }

    protected IHttpClientFactory HttpClientFactory
    {
        get
        {
            return _httpClientFactory;
        }
    }

    protected IClientRepository ClientRepository
    {
        get
        {
            return _clientRepository;
        }
    }

    public virtual async Task<IEnumerable<string>> GetRedirectionUrls(Client client, CancellationToken cancellationToken)
    {
        List<string> result = client.RedirectionUrls == null ? new List<string>() : client.RedirectionUrls.ToList();
        result.AddRange(await GetSectorIdentifierUrls(client, cancellationToken));
        return result;
    }

    public async Task<IEnumerable<string>> GetSectorIdentifierUrls(Client client, CancellationToken cancellationToken)
    {
        var result = new List<string>();
        if (!string.IsNullOrWhiteSpace(client.SectorIdentifierUri))
        {
            using (var httpClient = _httpClientFactory.GetHttpClient())
            {
                var httpResult = await httpClient.GetAsync(client.SectorIdentifierUri, cancellationToken);
                if (httpResult.IsSuccessStatusCode)
                {
                    var json = await httpResult.Content.ReadAsStringAsync();
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var jArr = JsonSerializer.Deserialize<IEnumerable<string>>(json);
                        if (jArr != null)
                        {
                            foreach (var record in jArr)
                                result.Add(record.ToString());
                        }
                    }
                }
            }
        }

        return result;
    }

    public async Task<JsonWebKey> ResolveJsonWebKey(Client client, string kid, CancellationToken cancellationToken)
    {
        var jwks = await ResolveJsonWebKeys(client, cancellationToken);
        return jwks.FirstOrDefault(j => j.KeyId == kid);
    }

    public async Task<IEnumerable<JsonWebKey>> ResolveJsonWebKeys(Client client, CancellationToken cancellationToken)
    {
        if (client.JsonWebKeys != null && client.JsonWebKeys.Any()) return client.JsonWebKeys;
        return await ResolveJsonWebKeys(client.JwksUri, cancellationToken);
    }

    public async Task<IEnumerable<JsonWebKey>> ResolveJsonWebKeys(string jwksUri, CancellationToken cancellationToken)
    {
        Uri uri = null;
        if (string.IsNullOrWhiteSpace(jwksUri) || !Uri.TryCreate(jwksUri, UriKind.Absolute, out uri)) return new JsonWebKey[0];
        using (var httpClient = _httpClientFactory.GetHttpClient())
        {
            httpClient.BaseAddress = uri;
            var request = await httpClient.GetAsync(uri.AbsoluteUri, cancellationToken).ConfigureAwait(false);
            request.EnsureSuccessStatusCode();
            var json = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
            var keysJson = JsonObject.Parse(json)["keys"].AsArray();
            var jsonWebKeys = keysJson.Select(k => new JsonWebKey(k.ToString()));
            return jsonWebKeys;
        }
    }

    public bool IsNonPreRegisteredRelyingParty(string clientId)
    {
        if (clientId.StartsWith($"{SimpleIdServer.Did.Constants.Scheme}:")) return true;
        return false;
    }

    public virtual Task<Client> ResolveClient(string realm, string clientId, CancellationToken cancellationToken)
        => _clientRepository.GetByClientId(realm, clientId, cancellationToken);

    public async Task<Client> ResolveSelfDeclaredClient(JsonObject request, CancellationToken cancellationToken)
    {
        var clientMetadataUri = request.GetClientMetadataUri();
        var clientMetadata = request.GetClientMetadata();
        var clientId = request.GetClientId();
        if (clientMetadata == null)
            clientMetadata = await DownloadClientMetadata(clientMetadataUri, cancellationToken);

        clientMetadata.ClientId = clientId;
        clientMetadata.IsSelfIssueEnabled = true;
        return clientMetadata;
    }

    /// <summary>
    /// The client_metadata_uri is chosen by an anonymous client : by default, it must be an HTTPS URL hosted on a public network.
    /// </summary>
    private async Task<Client> DownloadClientMetadata(string clientMetadataUri, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(clientMetadataUri, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttps || (_allowPrivateNetworkClientMetadataUri && uri.Scheme == Uri.UriSchemeHttp)))
            throw new OAuthException(ErrorCodes.INVALID_CLIENT_METADATA_URI, Global.InvalidClientMetadataUri);
        using (var httpClient = _allowPrivateNetworkClientMetadataUri ? _httpClientFactory.GetHttpClient() : PublicNetwork.CreateHttpClient())
        {
            try
            {
                var httpResponse = await httpClient.GetAsync(uri, cancellationToken);
                if (!httpResponse.IsSuccessStatusCode)
                    throw new OAuthException(ErrorCodes.INVALID_CLIENT_METADATA_URI, Global.InvalidClientMetadataUri);
                var json = await httpResponse.Content.ReadAsStringAsync(cancellationToken);
                var result = JsonSerializer.Deserialize<Client>(json);
                if (result == null) throw new OAuthException(ErrorCodes.INVALID_CLIENT_METADATA_URI, Global.InvalidClientMetadataUri);
                return result;
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException || ex is JsonException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new OAuthException(ErrorCodes.INVALID_CLIENT_METADATA_URI, Global.InvalidClientMetadataUri);
            }
        }
    }
}
