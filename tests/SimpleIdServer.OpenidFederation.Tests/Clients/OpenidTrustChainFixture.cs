// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using SimpleIdServer.OpenidFederation.Apis.OpenidFederation;
using SimpleIdServer.OpenidFederation.Clients;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleIdServer.OpenidFederation.Tests.Clients;

public class OpenidTrustChainFixture
{
    private const string Sub = "https://entity.com";

    [Test]
    public void When_EntityStatement_Is_Signed_With_Certificate_Not_Matching_The_PublicKey_Then_It_Is_Rejected()
    {
        // ARRANGE
        using var victim = RSA.Create(2048);
        using var attacker = RSA.Create(2048);
        var trustChain = BuildTrustChain(victim, attacker, attacker);

        // ACT
        var result = trustChain.Validate();

        // ASSERT
        Assert.That(result.ErrorMessages, Is.Not.Empty);
    }

    [Test]
    public void When_Forged_EntityStatement_Is_Received_Then_Entity_Cannot_Be_Impersonated()
    {
        // ARRANGE
        using var victim = RSA.Create(2048);
        using var attacker = RSA.Create(2048);
        BuildTrustChain(victim, attacker, attacker).Validate();

        // ACT
        var forgedResult = BuildTrustChain(victim, null, attacker).Validate();
        var result = BuildTrustChain(victim, null, victim).Validate();

        // ASSERT
        Assert.That(forgedResult.ErrorMessages, Is.Not.Empty);
        Assert.That(result.ErrorMessages, Is.Empty);
    }

    [Test]
    public void When_EntityStatement_Contains_Certificate_Matching_The_PublicKey_Then_It_Is_Accepted()
    {
        // ARRANGE
        using var entity = RSA.Create(2048);
        var trustChain = BuildTrustChain(entity, entity, entity);

        // ACT
        var result = trustChain.Validate();

        // ASSERT
        Assert.That(result.ErrorMessages, Is.Empty);
    }

    private static OpenidTrustChain BuildTrustChain(RSA publicKey, RSA? certificateKey, RSA signingKey)
    {
        var parameters = publicKey.ExportParameters(false);
        var jwk = new JsonObject
        {
            { "kty", "RSA" },
            { "kid", "keyId" },
            { "n", Base64UrlEncoder.Encode(parameters.Modulus) },
            { "e", Base64UrlEncoder.Encode(parameters.Exponent) }
        };
        if (certificateKey != null)
        {
            var request = new CertificateRequest("CN=test", certificateKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            jwk.Add("x5c", new JsonArray(Convert.ToBase64String(certificate.RawData)));
        }

        var payload = new JsonObject
        {
            { "iss", Sub },
            { "sub", Sub },
            { "exp", EpochTime.GetIntDate(DateTime.UtcNow.AddMinutes(5)) },
            { "jwks", new JsonObject { { "keys", new JsonArray(jwk) } } }
        }.ToJsonString();
        var jws = new JsonWebTokenHandler().CreateToken(payload, new SigningCredentials(new RsaSecurityKey(signingKey) { KeyId = "keyId" }, SecurityAlgorithms.RsaSha256));
        return new OpenidTrustChain(new List<EntityStatement> { new EntityStatement(jws, JsonSerializer.Deserialize<OpenidFederationResult>(payload)!) }, Sub);
    }
}
