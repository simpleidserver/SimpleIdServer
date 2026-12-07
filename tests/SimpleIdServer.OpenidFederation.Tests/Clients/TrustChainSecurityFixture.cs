// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using SimpleIdServer.OpenidFederation.Apis.OpenidFederation;
using SimpleIdServer.OpenidFederation.Clients;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleIdServer.OpenidFederation.Tests.Clients;

public class TrustChainSecurityFixture
{
    private const string TrustAnchor = "https://ta.com";
    private const string Rp = "https://rp.com";
    private const string Attacker = "https://attacker.com";
    private readonly RSA _taKey = RSA.Create(2048);
    private readonly RSA _rpKey = RSA.Create(2048);
    private readonly RSA _attackerKey = RSA.Create(2048);

    [OneTimeTearDown]
    public void Dispose()
    {
        _taKey.Dispose();
        _rpKey.Dispose();
        _attackerKey.Dispose();
    }

    #region Validate

    [Test]
    public void When_EveryStatement_Is_Signed_By_Its_Superior_Then_TrustChain_Is_Valid()
        => Assert.That(Validate(
            Build(Rp, Rp, _rpKey, _rpKey),
            Build(TrustAnchor, Rp, _taKey, _rpKey),
            Build(TrustAnchor, TrustAnchor, _taKey, _taKey)), Is.Empty);

    [Test]
    public void When_Keys_Of_The_Leaf_Are_Not_Trusted_By_The_Superior_Then_TrustChain_Is_Invalid()
        => Assert.That(Validate(
            Build(Rp, Rp, _attackerKey, _attackerKey),
            Build(TrustAnchor, Rp, _taKey, _rpKey),
            Build(TrustAnchor, TrustAnchor, _taKey, _taKey)), Is.Not.Empty);

    [Test]
    public void When_Statement_Of_The_Superior_Is_Not_About_The_Leaf_Then_TrustChain_Is_Invalid()
        => Assert.That(Validate(
            Build(Attacker, Attacker, _rpKey, _rpKey),
            Build(TrustAnchor, Rp, _taKey, _rpKey),
            Build(TrustAnchor, TrustAnchor, _taKey, _taKey)), Is.Not.Empty);

    [Test]
    public void When_Statement_Is_Not_Signed_By_The_TrustAnchor_Then_TrustChain_Is_Invalid()
        => Assert.That(Validate(
            Build(Attacker, Attacker, _attackerKey, _attackerKey),
            Build(TrustAnchor, Attacker, _attackerKey, _attackerKey),
            Build(TrustAnchor, TrustAnchor, _taKey, _taKey)), Is.Not.Empty);

    [Test]
    public void When_Entity_Has_Several_Keys_Then_TrustChain_Is_Valid()
    {
        using var newKey = RSA.Create(2048);
        Assert.That(Validate(
            Build(Rp, Rp, _rpKey, newKey, _rpKey),
            Build(TrustAnchor, Rp, _taKey, newKey, _rpKey),
            Build(TrustAnchor, TrustAnchor, _taKey, newKey, _taKey)), Is.Empty);
    }

    [Test]
    public void When_Entity_Has_No_Key_Then_TrustChain_Is_Invalid()
        => Assert.That(Validate(
            Build(Rp, Rp, _rpKey),
            Build(TrustAnchor, Rp, _taKey, _rpKey),
            Build(TrustAnchor, TrustAnchor, _taKey, _taKey)), Is.Not.Empty);

    [Test]
    public void When_Statement_Has_No_Expiration_Then_TrustChain_Is_Invalid()
        => Assert.That(Validate(
            Build(Rp, Rp, _rpKey, p => p.Remove("exp"), _rpKey),
            Build(TrustAnchor, Rp, _taKey, _rpKey),
            Build(TrustAnchor, TrustAnchor, _taKey, _taKey)), Is.Not.Empty);

    #endregion

    #region Resolve

    [Test]
    public async Task When_Rp_Is_Trusted_Then_TrustChain_Is_Resolved()
    {
        // ARRANGE
        using var resolver = BuildResolver(new Dictionary<string, string>
        {
            { $"{Rp}/.well-known/openid-federation", Build(Rp, Rp, _rpKey, p => AddAuthorities(p, TrustAnchor), _rpKey) },
            { $"{TrustAnchor}/.well-known/openid-federation", Build(TrustAnchor, TrustAnchor, _taKey, p => AddFetchEndpoint(p, $"{TrustAnchor}/fetch"), _taKey) },
            { $"{TrustAnchor}/fetch?iss={TrustAnchor}&sub={Rp}", Build(TrustAnchor, Rp, _taKey, _rpKey) }
        });

        // ACT
        var trustChains = await resolver.ResolveTrustChainsFromClientId(Rp, CancellationToken.None);

        // ASSERT
        Assert.That(trustChains.Count, Is.EqualTo(1));
        Assert.That(trustChains[0].EntityStatements.Count, Is.EqualTo(3));
        Assert.That(trustChains[0].TrustAnchor!.FederationResult.Sub, Is.EqualTo(TrustAnchor));
        Assert.That(trustChains[0].Validate().ErrorMessages, Is.Empty);
    }

    [Test]
    public void When_Entity_Publishes_The_Configuration_Of_Another_Entity_Then_Exception_Is_Thrown()
    {
        using var resolver = BuildResolver(new Dictionary<string, string>
        {
            { $"{Attacker}/.well-known/openid-federation", Build(TrustAnchor, TrustAnchor, _attackerKey, _attackerKey) }
        });
        Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTrustChainsFromClientId(Attacker, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveOpenidFederation(Attacker, CancellationToken.None));
    }

    [Test]
    public void When_Authority_Publishes_The_Configuration_Of_The_TrustAnchor_Then_Exception_Is_Thrown()
    {
        const string authority = "https://authority.com";
        using var resolver = BuildResolver(new Dictionary<string, string>
        {
            { $"{Attacker}/.well-known/openid-federation", Build(Attacker, Attacker, _attackerKey, p => AddAuthorities(p, authority), _attackerKey) },
            { $"{authority}/.well-known/openid-federation", Build(TrustAnchor, TrustAnchor, _attackerKey, p => AddFetchEndpoint(p, $"{authority}/fetch"), _attackerKey) },
            { $"{authority}/fetch?iss={authority}&sub={Attacker}", Build(TrustAnchor, Attacker, _attackerKey, _attackerKey) }
        });
        Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTrustChainsFromClientId(Attacker, CancellationToken.None));
    }

    /// <summary>
    /// The path 'attacker;authority;x' must not be interpreted as the superior of 'attacker;authority'.
    /// </summary>
    [Test]
    public void When_Authority_Contains_The_Separator_Then_It_Is_Rejected()
    {
        const string authority = "https://authority.com";
        const string secondAuthority = $"{authority};x";
        using var resolver = BuildResolver(new Dictionary<string, string>
        {
            { $"{Attacker}/.well-known/openid-federation", Build(Attacker, Attacker, _attackerKey, p => AddAuthorities(p, authority, secondAuthority), _attackerKey) },
            { $"{authority}/.well-known/openid-federation", Build(authority, authority, _attackerKey, p => AddFetchEndpoint(p, $"{Attacker}/fetch1"), _attackerKey) },
            { $"{secondAuthority}/.well-known/openid-federation", Build(secondAuthority, secondAuthority, _attackerKey, p => AddFetchEndpoint(p, $"{Attacker}/fetch2"), _attackerKey) },
            { $"{Attacker}/fetch1?iss={authority}&sub={Attacker}", Build(authority, Attacker, _attackerKey, _attackerKey) },
            { $"{Attacker}/fetch2?iss={secondAuthority}&sub={Attacker}", Build(secondAuthority, Attacker, _attackerKey, _attackerKey) }
        });
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTrustChainsFromClientId(Attacker, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo(Resources.Global.ImpossibleToResolveTrustChain));
    }

    [Test]
    public void When_Authorities_Are_Infinite_Then_Number_Of_Requests_Is_Limited()
    {
        // ARRANGE
        var nbRequests = 0;
        using var resolver = BuildResolver(uri =>
        {
            var nb = Interlocked.Increment(ref nbRequests);
            if (nb > 1000) return null;
            const string suffix = "/.well-known/openid-federation";
            if (!uri.EndsWith(suffix)) return Build(QueryParameter(uri, "iss"), QueryParameter(uri, "sub"), _attackerKey, _attackerKey);
            var entityId = uri.Substring(0, uri.Length - suffix.Length);
            return Build(entityId, entityId, _attackerKey, p =>
            {
                AddAuthorities(p, $"https://{Guid.NewGuid()}.com", $"https://{Guid.NewGuid()}.com");
                AddFetchEndpoint(p, $"{entityId}/fetch");
            }, _attackerKey);
        });

        // ACT
        Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveTrustChainsFromClientId(Attacker, CancellationToken.None));

        // ASSERT
        Assert.That(nbRequests, Is.LessThanOrEqualTo(50));
    }

    #endregion

    private static List<string> Validate(params string[] entityStatements)
    {
        var lst = entityStatements.Select(e => new EntityStatement(e, JsonSerializer.Deserialize<OpenidFederationResult>(Base64UrlEncoder.Decode(e.Split('.')[1]))!)).ToList();
        return new OpenidTrustChain(lst, "path").Validate().ErrorMessages;
    }

    private static string Build(string iss, string sub, RSA signingKey, params RSA[] keys)
        => Build(iss, sub, signingKey, _ => { }, keys);

    private static string Build(string iss, string sub, RSA signingKey, Action<JsonObject> enrich, params RSA[] keys)
    {
        var payload = new JsonObject
        {
            { "iss", iss },
            { "sub", sub },
            { "exp", EpochTime.GetIntDate(DateTime.UtcNow.AddMinutes(5)) },
            { "jwks", new JsonObject { { "keys", new JsonArray(keys.Select(k => (JsonNode)ToJwk(k)).ToArray()) } } }
        };
        enrich(payload);
        return new JsonWebTokenHandler().CreateToken(payload.ToJsonString(), new SigningCredentials(new RsaSecurityKey(signingKey), SecurityAlgorithms.RsaSha256));
    }

    private static JsonObject ToJwk(RSA key)
    {
        var parameters = key.ExportParameters(false);
        return new JsonObject
        {
            { "kty", "RSA" },
            { "n", Base64UrlEncoder.Encode(parameters.Modulus) },
            { "e", Base64UrlEncoder.Encode(parameters.Exponent) }
        };
    }

    private static void AddAuthorities(JsonObject payload, params string[] authorities)
        => payload.Add("authority_hints", new JsonArray(authorities.Select(a => (JsonNode)a).ToArray()));

    private static void AddFetchEndpoint(JsonObject payload, string url)
        => payload.Add("metadata", new JsonObject { { "federation_entity", new JsonObject { { "federation_fetch_endpoint", url } } } });

    private static string QueryParameter(string uri, string name)
        => new Uri(uri).Query.TrimStart('?').Split('&').Select(p => p.Split('=')).First(p => p[0] == name)[1];

    private static TrustChainResolver BuildResolver(Dictionary<string, string> responses)
        => BuildResolver(uri => responses.TryGetValue(uri, out var response) ? response : null);

    private static TrustChainResolver BuildResolver(Func<string, string?> callback)
        => TrustChainResolver.New(new HttpClient(new FakeHttpMessageHandler(callback)));

    private class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<string, string?> _callback;

        public FakeHttpMessageHandler(Func<string, string?> callback)
        {
            _callback = callback;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            var content = _callback(request.RequestUri!.OriginalString);
            return content == null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) };
        }
    }
}
