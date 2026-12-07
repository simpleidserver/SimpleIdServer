// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SimpleIdServer.IdServer.Domains;
using SimpleIdServer.OpenidFederation;
using SimpleIdServer.OpenidFederation.Apis.OpenidFederation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TechTalk.SpecFlow;
using Xunit;

namespace SimpleIdServer.IdServer.Host.Acceptance.Tests.Steps
{
    [Binding]
    public class FederationTrustChainSteps
    {
        private readonly ScenarioContext _scenarioContext;
        private readonly SigningCredentials _attacker = new SigningCredentials(new RsaSecurityKey(RSA.Create(2048)) { KeyId = "attackerKeyId" }, SecurityAlgorithms.RsaSha256);

        public FederationTrustChainSteps(ScenarioContext scenarioContext)
        {
            _scenarioContext = scenarioContext;
        }

        [Given("attacker publishes the entity configuration of '(.*)' on '(.*)'")]
        public void GivenAttackerPublishesEntityConfiguration(string entityId, string url, Table table)
        {
            var entityStatement = BuildEntityStatement(entityId, entityId, _attacker);
            AddRelyingParty(entityStatement, _attacker, table);
            Publish($"{url}/.well-known/openid-federation", entityStatement);
        }

        [Given("attacker publishes the federation authority '(.*)' on '(.*)', which trusts '(.*)'")]
        public void GivenAttackerPublishesFederationAuthority(string entityId, string url, string subordinate)
        {
            var configuration = BuildEntityStatement(entityId, entityId, _attacker);
            configuration.Metadata.FederationEntity = new FederationEntityResult { FederationFetchEndpoint = $"{url}/federation_fetch" };
            Publish($"{url}/.well-known/openid-federation", configuration);
            Publish($"{url}/federation_fetch?iss={url}&sub={subordinate}", BuildEntityStatement(entityId, subordinate, _attacker));
        }

        [Given("attacker builds the entity statement of '([^']*)'")]
        public void GivenAttackerBuildsEntityStatement(string entityId, Table table)
            => SetEntityStatement(entityId, null, _attacker, table);

        [Given("attacker builds the entity statement of '([^']*)', with authority '([^']*)'")]
        public void GivenAttackerBuildsEntityStatementWithAuthority(string entityId, string authority, Table table)
            => SetEntityStatement(entityId, authority, _attacker, table);

        [Given("trusted Relying Party '(.*)' builds its entity statement")]
        public void GivenTrustedRelyingPartyBuildsEntityStatement(string entityId, Table table)
            => SetEntityStatement(entityId, "http://ta.com", IdServerConfiguration.RpSigningCredential, table);

        [When("attacker builds client assertion for '(.*)'")]
        public void WhenAttackerBuildsClientAssertion(string clientId)
        {
            var assertion = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = clientId,
                Audience = "https://localhost:8080/token",
                Claims = new Dictionary<string, object> { { "sub", clientId }, { "jti", Guid.NewGuid().ToString() } },
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = _attacker
            });
            _scenarioContext.Set(assertion, "clientAssertion");
        }

        [When("extract the Relying Party from the registration response")]
        public async Task WhenExtractRelyingParty()
        {
            var httpResponseMessage = _scenarioContext["httpResponseMessage"] as HttpResponseMessage;
            var content = await httpResponseMessage.Content.ReadAsStringAsync();
            var payload = JsonNode.Parse(Base64UrlEncoder.Decode(new JsonWebTokenHandler().ReadJsonWebToken(content).EncodedPayload));
            var relyingParty = payload["metadata"][EntityStatementTypes.OpenidRelyingParty].ToJsonString();
            _scenarioContext.Set(JsonDocument.Parse(relyingParty), "jsonHttpBody");
        }

        [Then("Relying Party scopes are '(.*)'")]
        public void ThenRelyingPartyScopesAre(string scopes)
        {
            var relyingParty = _scenarioContext["jsonHttpBody"] as JsonDocument;
            var values = relyingParty.RootElement.GetProperty("scope").GetString().Split(' ').OrderBy(s => s, StringComparer.Ordinal);
            Assert.Equal(scopes, string.Join(" ", values));
        }

        private void SetEntityStatement(string entityId, string authority, SigningCredentials signingCredentials, Table table)
        {
            var entityStatement = BuildEntityStatement(entityId, entityId, signingCredentials);
            if (authority != null) entityStatement.AuthorityHints = new List<string> { authority };
            AddRelyingParty(entityStatement, signingCredentials, table);
            _scenarioContext.Set(Sign(entityStatement, signingCredentials), "entityStatement");
        }

        private void Publish(string url, OpenidFederationResult entityStatement)
        {
            if (!_scenarioContext.TryGetValue(FakeHttpMessageHandler.FederationResponsesKey, out Dictionary<string, string> responses))
            {
                responses = new Dictionary<string, string>();
                _scenarioContext.Set(responses, FakeHttpMessageHandler.FederationResponsesKey);
            }

            responses[url] = Sign(entityStatement, _attacker);
        }

        private static string Sign(OpenidFederationResult entityStatement, SigningCredentials signingCredentials)
            => new JsonWebTokenHandler().CreateToken(JsonSerializer.Serialize(entityStatement), signingCredentials);

        private static OpenidFederationResult BuildEntityStatement(string issuer, string subject, SigningCredentials signingCredentials)
        {
            var now = DateTime.UtcNow;
            var jwk = JsonNode.Parse(JsonSerializer.Serialize(signingCredentials.SerializePublicJWK())).AsObject();
            return new OpenidFederationResult
            {
                Iss = issuer,
                Sub = subject,
                Iat = EpochTime.GetIntDate(now),
                Exp = EpochTime.GetIntDate(now.AddMinutes(5)),
                Jwks = new OpenidFederationJwksResult { JsonWebKeys = new List<JsonObject> { jwk } }
            };
        }

        private static void AddRelyingParty(OpenidFederationResult entityStatement, SigningCredentials signingCredentials, Table table)
        {
            var client = new Client
            {
                ClientId = entityStatement.Sub,
                ClientRegistrationTypesSupported = new List<string> { ClientRegistrationMethods.Automatic, ClientRegistrationMethods.Explicit },
                RedirectionUrls = new List<string> { "https://relyingparty.com/callback" },
                ResponseTypes = new List<string> { "code" },
                GrantTypes = new List<string> { "authorization_code", "client_credentials" },
                TokenEndPointAuthMethod = "private_key_jwt"
            };
            var jwk = signingCredentials.SerializePublicJWK();
            jwk.Alg = SecurityAlgorithms.RsaSha256;
            jwk.Use = "sig";
            client.Add(signingCredentials.Kid, jwk, "sig", SecurityKeyTypes.RSA);
            var values = table.Rows.ToDictionary(r => r["Key"], r => r["Value"]);
            if (values.Remove("scope", out var scope)) client.Scopes = scope.Split(' ').Select(s => new Scope { Name = s }).ToList();
            var metadata = JsonNode.Parse(JsonSerializer.Serialize(client)).AsObject();
            foreach (var kvp in values) metadata[kvp.Key] = bool.TryParse(kvp.Value, out var b) ? JsonValue.Create(b) : JsonValue.Create(kvp.Value);
            entityStatement.Metadata.OtherParameters.Add(EntityStatementTypes.OpenidRelyingParty, metadata);
        }
    }
}
