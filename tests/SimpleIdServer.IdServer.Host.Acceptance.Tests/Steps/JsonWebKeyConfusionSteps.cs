// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using TechTalk.SpecFlow;

namespace SimpleIdServer.IdServer.Host.Acceptance.Tests.Steps
{
    [Binding]
    public class JsonWebKeyConfusionSteps
    {
        private readonly ScenarioContext _scenarioContext;
        private readonly RSA _victim = RSA.Create(2048);
        private readonly RSA _attacker = RSA.Create(2048);

        public JsonWebKeyConfusionSteps(ScenarioContext scenarioContext)
        {
            _scenarioContext = scenarioContext;
        }

        [When("build RSA DPoP proof with public key of the client '(.*)', certificate of the attacker and algorithm '(.*)'")]
        public void WhenBuildDPoPProofWithPublicKeyOfClient(string clientId, string alg, Table table)
            => BuildDPoPProof(GetKey(clientId), _attacker, _attacker, alg, table);

        [When("build RSA DPoP proof with public key of the victim, certificate of the attacker and algorithm '(.*)'")]
        public void WhenBuildDPoPProofWithPublicKeyOfVictim(string alg, Table table)
            => BuildDPoPProof(_victim, _attacker, _attacker, alg, table);

        [When("build RSA DPoP proof with key of the victim and algorithm '(.*)'")]
        public void WhenBuildDPoPProofWithKeyOfVictim(string alg, Table table)
            => BuildDPoPProof(_victim, null, _victim, alg, table);

        [When("attacker builds client assertion for the client '(.*)' with algorithm '(.*)'")]
        public void WhenAttackerBuildsClientAssertion(string clientId, string alg)
            => BuildClientAssertion(clientId, _attacker, alg);

        [When("client '(.*)' builds client assertion with algorithm '(.*)'")]
        public void WhenClientBuildsClientAssertion(string clientId, string alg)
            => BuildClientAssertion(clientId, GetKey(clientId), alg);

        private static RSA GetKey(string clientId)
            => ((RsaSecurityKey)IdServerConfiguration.ClientSigningCredentials[clientId].Key).Rsa;

        private void BuildDPoPProof(RSA publicKey, RSA certificateKey, RSA signingKey, string alg, Table table)
        {
            var parameters = publicKey.ExportParameters(false);
            var jwk = new JsonObject
            {
                { "kty", "RSA" },
                { "n", Base64UrlEncoder.Encode(parameters.Modulus) },
                { "e", Base64UrlEncoder.Encode(parameters.Exponent) }
            };
            if (certificateKey != null)
            {
                var request = new CertificateRequest("CN=attacker", certificateKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                jwk.Add("x5c", new JsonArray(Convert.ToBase64String(certificate.RawData)));
            }

            var now = DateTime.UtcNow;
            var header = new JsonObject { { "typ", "dpop+jwt" }, { "alg", alg }, { "jwk", jwk } };
            var payload = new JsonObject
            {
                { "iat", EpochTime.GetIntDate(now) },
                { "nbf", EpochTime.GetIntDate(now) },
                { "exp", EpochTime.GetIntDate(now.AddSeconds(200)) }
            };
            foreach (var row in table.Rows) payload.Add(row["Key"], row["Value"]);
            var content = $"{Base64UrlEncoder.Encode(header.ToJsonString())}.{Base64UrlEncoder.Encode(payload.ToJsonString())}";
            var securityKey = new RsaSecurityKey(signingKey);
            var signature = securityKey.CryptoProviderFactory.CreateForSigning(securityKey, alg).Sign(Encoding.UTF8.GetBytes(content));
            _scenarioContext.Set($"{content}.{Base64UrlEncoder.Encode(signature)}", "DPOP");
        }

        private void BuildClientAssertion(string clientId, RSA signingKey, string alg)
        {
            var assertion = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = clientId,
                Audience = "https://localhost:8080",
                Claims = new Dictionary<string, object> { { "sub", clientId }, { "jti", Guid.NewGuid().ToString() } },
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(signingKey) { KeyId = "keyId" }, alg)
            });
            _scenarioContext.Set(assertion, "clientAssertion");
        }
    }
}
