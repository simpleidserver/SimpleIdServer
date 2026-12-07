// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NUnit.Framework;
using SimpleIdServer.DPoP;
using SimpleIdServer.IdServer.Authenticate;
using SimpleIdServer.IdServer.Authenticate.AssertionParsers;
using SimpleIdServer.IdServer.Authenticate.Handlers;
using SimpleIdServer.IdServer.Domains;
using SimpleIdServer.IdServer.Exceptions;
using SimpleIdServer.IdServer.Helpers;
using SimpleIdServer.IdServer.Jwt;
using SimpleIdServer.IdServer.Options;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleIdServer.IdServer.Tests
{
    /// <summary>
    /// An RSA JSON Web Key coming from a client or from a request can carry both 'n' / 'e' and a certificate 'x5c' which doesn't match them.
    /// The signature must always be checked with the key identified by 'n' / 'e', otherwise a third party can impersonate the owner of this key.
    /// </summary>
    public class JsonWebKeyConfusionFixture
    {
        private const string Kid = "keyId";
        private const string Issuer = "https://localhost:8080";
        private const string TokenEndpoint = "https://localhost:8080/token";
        private static readonly string[] SupportedAlgs = new[]
        {
            SecurityAlgorithms.RsaSha256, SecurityAlgorithms.RsaSha384, SecurityAlgorithms.RsaSha512,
            SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512
        };

        private RSA _victim;
        private RSA _attacker;

        [SetUp]
        public void SetUp()
        {
            _victim = RSA.Create(2048);
            _attacker = RSA.Create(2048);
        }

        [TearDown]
        public void TearDown()
        {
            _victim.Dispose();
            _attacker.Dispose();
        }

        #region DPoP

        [TestCase(SecurityAlgorithms.RsaSha256)]
        [TestCase(SecurityAlgorithms.RsaSha384)]
        [TestCase(SecurityAlgorithms.RsaSha512)]
        public void When_DPoPProof_Contains_PublicKey_Of_Victim_And_Certificate_Of_Attacker_Then_It_Is_Rejected(string alg)
        {
            var result = ValidateDPoP(BuildDPoP(BuildJwk(_victim, _attacker), new RsaSecurityKey(_attacker), alg));

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.ErrorMessage, Is.EqualTo("the DPoP signature is not valid"));
        }

        [TestCase(SecurityAlgorithms.RsaSha256)]
        [TestCase(SecurityAlgorithms.RsaSha384)]
        [TestCase(SecurityAlgorithms.RsaSha512)]
        public void When_Forged_DPoPProof_Is_Received_Then_Victim_Can_Still_Use_Its_Key(string alg)
        {
            ValidateDPoP(BuildDPoP(BuildJwk(_victim, _attacker), new RsaSecurityKey(_attacker), alg));
            var result = ValidateDPoP(BuildDPoP(BuildJwk(_victim), new RsaSecurityKey(_victim), alg));

            Assert.That(result.IsValid, Is.True, result.ErrorMessage);
        }

        [Test]
        public void When_Forged_DPoPProof_Is_Received_Then_Another_Forged_DPoPProof_Without_Certificate_Is_Rejected()
        {
            ValidateDPoP(BuildDPoP(BuildJwk(_victim, _attacker), new RsaSecurityKey(_attacker), SecurityAlgorithms.RsaSha256));
            var result = ValidateDPoP(BuildDPoP(BuildJwk(_victim), new RsaSecurityKey(_attacker), SecurityAlgorithms.RsaSha256));

            Assert.That(result.IsValid, Is.False);
        }

        [Test]
        public void When_DPoPProof_Contains_Only_A_Certificate_Then_It_Is_Rejected()
        {
            var jwk = BuildJwk(_attacker, _attacker);
            jwk.Remove("n");
            jwk.Remove("e");

            var result = ValidateDPoP(BuildDPoP(jwk, new RsaSecurityKey(_attacker), SecurityAlgorithms.RsaSha256));

            Assert.That(result.IsValid, Is.False);
        }

        [Test]
        public void When_DPoPProof_Algorithm_Does_Not_Match_The_Key_Then_It_Is_Rejected()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var result = ValidateDPoP(BuildDPoP(BuildJwk(_victim), new ECDsaSecurityKey(ecdsa), SecurityAlgorithms.EcdsaSha256));

            Assert.That(result.IsValid, Is.False);
        }

        [TestCase(SecurityAlgorithms.RsaSha256)]
        [TestCase(SecurityAlgorithms.RsaSha384)]
        [TestCase(SecurityAlgorithms.RsaSha512)]
        public void When_DPoPProof_Contains_A_Certificate_Matching_The_PublicKey_Then_It_Is_Accepted(string alg)
        {
            var result = ValidateDPoP(BuildDPoP(BuildJwk(_victim, _victim), new RsaSecurityKey(_victim), alg));

            Assert.That(result.IsValid, Is.True, result.ErrorMessage);
        }

        [TestCase(SecurityAlgorithms.EcdsaSha256)]
        [TestCase(SecurityAlgorithms.EcdsaSha384)]
        [TestCase(SecurityAlgorithms.EcdsaSha512)]
        public void When_DPoPProof_Is_Signed_With_An_Elliptic_Curve_Then_It_Is_Accepted(string alg)
        {
            var claims = new[] { new System.Security.Claims.Claim("htm", "POST"), new System.Security.Claims.Claim("htu", TokenEndpoint) };
            var result = ValidateDPoP(new DPoPHandler().CreateES(claims, alg).Token);

            Assert.That(result.IsValid, Is.True, result.ErrorMessage);
        }

        #endregion

        #region private_key_jwt

        [TestCase(SecurityAlgorithms.RsaSha256)]
        [TestCase(SecurityAlgorithms.RsaSha384)]
        [TestCase(SecurityAlgorithms.RsaSha512)]
        public async Task When_Forged_DPoPProof_Is_Received_Then_Client_Cannot_Be_Impersonated(string alg)
        {
            var client = BuildClient("B", BuildJwk(_victim));

            ValidateDPoP(BuildDPoP(BuildJwk(_victim, _attacker), new RsaSecurityKey(_attacker), alg));

            Assert.ThrowsAsync<OAuthException>(() => Authenticate(client, BuildAssertion("B", _attacker, alg)));
            Assert.That(await Authenticate(client, BuildAssertion("B", _victim, alg)), Is.True);
        }

        [TestCase(SecurityAlgorithms.RsaSha256)]
        [TestCase(SecurityAlgorithms.RsaSha384)]
        [TestCase(SecurityAlgorithms.RsaSha512)]
        public async Task When_Client_Publishes_PublicKey_Of_Another_Client_Then_This_One_Cannot_Be_Impersonated(string alg)
        {
            var maliciousClient = BuildClient("A", BuildJwk(_victim, _attacker));
            var client = BuildClient("B", BuildJwk(_victim));

            Assert.ThrowsAsync<OAuthException>(() => Authenticate(maliciousClient, BuildAssertion("A", _attacker, alg)));

            Assert.ThrowsAsync<OAuthException>(() => Authenticate(client, BuildAssertion("B", _attacker, alg)));
            Assert.That(await Authenticate(client, BuildAssertion("B", _victim, alg)), Is.True);
        }

        [Test]
        public async Task When_Default_Cache_Of_SignatureProviders_Is_Poisoned_Then_Client_Cannot_Be_Impersonated()
        {
            const string alg = SecurityAlgorithms.RsaSha384;
            var client = BuildClient("B", BuildJwk(_victim));
            PoisonDefaultCache(alg);

            Assert.ThrowsAsync<OAuthException>(() => Authenticate(client, BuildAssertion("B", _attacker, alg)));
            Assert.That(await Authenticate(client, BuildAssertion("B", _victim, alg)), Is.True);
        }

        [Test]
        public async Task When_JsonWebKey_Of_Client_Contains_A_Matching_Certificate_Then_Client_Is_Authenticated()
        {
            var client = BuildClient("B", BuildJwk(_victim, _victim));

            Assert.That(await Authenticate(client, BuildAssertion("B", _victim, SecurityAlgorithms.RsaSha256)), Is.True);
        }

        [Test]
        public async Task When_JsonWebKey_Of_Client_Contains_Only_A_Certificate_Then_Client_Is_Authenticated()
        {
            var jwk = BuildJwk(_victim, _victim);
            jwk.Remove("n");
            jwk.Remove("e");
            var client = BuildClient("B", jwk);

            Assert.That(await Authenticate(client, BuildAssertion("B", _victim, SecurityAlgorithms.RsaSha256)), Is.True);
            Assert.ThrowsAsync<OAuthException>(() => Authenticate(client, BuildAssertion("B", _attacker, SecurityAlgorithms.RsaSha256)));
        }

        [Test]
        public async Task When_JsonWebKey_Of_Client_Is_An_Elliptic_Curve_Then_Client_Is_Authenticated()
        {
            var credentials = ClientKeyGenerator.GenerateECDsaSignatureKey(Kid);
            var publicKey = credentials.SerializePublicJWK();
            var client = BuildClient("B", new JsonObject { { "kty", "EC" }, { "kid", Kid }, { "crv", publicKey.Crv }, { "x", publicKey.X }, { "y", publicKey.Y } });

            Assert.That(await Authenticate(client, BuildAssertion("B", credentials)), Is.True);
        }

        #endregion

        #region client_secret_jwt

        [Test]
        public async Task When_Default_Cache_Is_Poisoned_Then_Client_Using_ClientSecretJwt_Cannot_Be_Impersonated()
        {
            const string alg = SecurityAlgorithms.RsaSha384;
            const string secret = "ProEMLh5e_qnzdNU";
            var client = BuildClient("B", BuildJwk(_victim));
            client.Secrets = new List<ClientSecret> { ClientSecret.Create(secret, HashAlgs.PLAINTEXT) };
            PoisonDefaultCache(alg);

            Assert.ThrowsAsync<OAuthException>(() => Handle(_attacker));
            Assert.That(await Handle(_victim), Is.True);

            Task<bool> Handle(RSA key)
            {
                var jwe = new JsonWebTokenHandler().EncryptToken(BuildAssertion("B", key, alg), new EncryptingCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.Aes128KW, SecurityAlgorithms.Aes128CbcHmacSha256));
                var handler = new OAuthClientSecretJwtAuthenticationHandler(new StandardClientHelper(null, null), Microsoft.Extensions.Logging.Abstractions.NullLogger<OAuthClientSecretJwtAuthenticationHandler>.Instance);
                return handler.Handle(new AuthenticateInstruction { ClientAssertion = jwe }, client, Issuer, CancellationToken.None);
            }
        }

        #endregion

        #region Request object

        [TestCase(true)]
        [TestCase(false)]
        public async Task When_RequestObject_Is_Not_Signed_By_The_Client_Then_It_Is_Rejected(bool isCachePoisoned)
        {
            const string alg = SecurityAlgorithms.RsaSha384;
            var client = BuildClient("B", isCachePoisoned ? BuildJwk(_victim) : BuildJwk(_victim, _attacker));
            if (isCachePoisoned) PoisonDefaultCache(alg);

            Assert.That((await ReadRequestObject(client, BuildAssertion("B", _attacker, alg), alg)).Error, Is.Not.Null);
            Assert.That((await ReadRequestObject(client, BuildAssertion("B", _victim, alg), alg)).Error, Is.Null);
        }

        [Test]
        public async Task When_RequestObject_Is_Signed_With_Unknown_Key_Then_It_Is_Rejected()
        {
            var client = BuildClient("B", BuildJwk(_victim));
            var assertion = BuildAssertion("B", new SigningCredentials(new RsaSecurityKey(_victim) { KeyId = "unknown" }, SecurityAlgorithms.RsaSha256));

            Assert.That((await ReadRequestObject(client, assertion, SecurityAlgorithms.RsaSha256)).Error, Is.Not.Null);
        }

        #endregion

        private static DPoPValidationResult ValidateDPoP(string proof)
            => new DPoPHandler().Validate(proof, SupportedAlgs, "POST", TokenEndpoint, 300);

        private static Task<bool> Authenticate(Client client, string assertion)
        {
            var handler = new OAuthClientPrivateKeyJwtAuthenticationHandler(new StandardClientHelper(null, null), new IClientAssertionParser[] { new ClientJwtAssertionParser() });
            return handler.Handle(new AuthenticateInstruction
            {
                ClientAssertionType = ClientJwtAssertionParser.TYPE,
                ClientAssertion = assertion
            }, client, Issuer, CancellationToken.None);
        }

        private static Task<ReadJsonWebTokenResult> ReadRequestObject(Client client, string request, string alg)
        {
            var builder = new JwtBuilder(null, new StandardClientHelper(null, null), null, Microsoft.Extensions.Options.Options.Create(new IdServerHostOptions()));
            return builder.ReadJsonWebToken(Constants.DefaultRealm, request, client, alg, null, CancellationToken.None);
        }

        /// <summary>
        /// Store into the cache shared by the whole process, the signature provider of the attacker under the identity of the victim.
        /// </summary>
        private void PoisonDefaultCache(string alg)
        {
            var poisonedKey = new JsonWebKey(BuildJwk(_victim, _attacker).ToJsonString());
            poisonedKey.CryptoProviderFactory.CreateForVerifying(poisonedKey, alg);
            var victimKey = new JsonWebKey(BuildJwk(_victim).ToJsonString());
            var payload = Encoding.UTF8.GetBytes("payload");
            var attackerKey = new RsaSecurityKey(_attacker);
            var signature = attackerKey.CryptoProviderFactory.CreateForSigning(attackerKey, alg).Sign(payload);
            // Ensure the test really reproduces the attack.
            Assert.That(victimKey.CryptoProviderFactory.CreateForVerifying(victimKey, alg).Verify(payload, signature), Is.True, "the cache is not poisoned");
        }

        private static Client BuildClient(string clientId, JsonObject jwk) => new Client
        {
            ClientId = clientId,
            SerializedJsonWebKeys = new List<ClientJsonWebKey>
            {
                new ClientJsonWebKey { Kid = Kid, SerializedJsonWebKey = jwk.ToJsonString() }
            }
        };

        private static JsonObject BuildJwk(RSA publicKey, RSA certificateKey = null)
        {
            var parameters = publicKey.ExportParameters(false);
            var result = new JsonObject
            {
                { "kty", "RSA" },
                { "kid", Kid },
                { "n", Base64UrlEncoder.Encode(parameters.Modulus) },
                { "e", Base64UrlEncoder.Encode(parameters.Exponent) }
            };
            if (certificateKey != null)
            {
                var request = new CertificateRequest("CN=test", certificateKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                result.Add("x5c", new JsonArray(Convert.ToBase64String(certificate.RawData)));
            }

            return result;
        }

        private static string BuildDPoP(JsonObject jwk, SecurityKey signingKey, string alg)
        {
            var now = DateTime.UtcNow;
            var header = new JsonObject { { "typ", "dpop+jwt" }, { "alg", alg }, { "jwk", jwk } };
            var payload = new JsonObject
            {
                { "htm", "POST" },
                { "htu", TokenEndpoint },
                { "iat", EpochTime.GetIntDate(now) },
                { "nbf", EpochTime.GetIntDate(now) },
                { "exp", EpochTime.GetIntDate(now.AddSeconds(200)) }
            };
            var content = $"{Base64UrlEncoder.Encode(header.ToJsonString())}.{Base64UrlEncoder.Encode(payload.ToJsonString())}";
            var signature = signingKey.CryptoProviderFactory.CreateForSigning(signingKey, alg).Sign(Encoding.UTF8.GetBytes(content));
            return $"{content}.{Base64UrlEncoder.Encode(signature)}";
        }

        private static string BuildAssertion(string clientId, RSA key, string alg)
            => BuildAssertion(clientId, new SigningCredentials(new RsaSecurityKey(key) { KeyId = Kid }, alg));

        private static string BuildAssertion(string clientId, SigningCredentials credentials)
            => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = clientId,
                Audience = Issuer,
                Claims = new Dictionary<string, object> { { "sub", clientId }, { "jti", Guid.NewGuid().ToString() } },
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = credentials
            });
    }
}
