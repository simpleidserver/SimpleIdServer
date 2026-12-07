// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SimpleIdServer.DPoP;
using SimpleIdServer.OpenidFederation.Apis.OpenidFederation;
using SimpleIdServer.OpenidFederation.Resources;
using System.Text.Json.Nodes;

namespace SimpleIdServer.OpenidFederation.Clients;

public class OpenidTrustChain
{
    public OpenidTrustChain(List<EntityStatement> entityStatements, string path)
    {
        EntityStatements = entityStatements;
        Path = path;
    }

    public List<EntityStatement> EntityStatements { get; private set; }
    public string Path { get; set; }
    public EntityStatement? TrustAnchor
    {
        get
        {
            return EntityStatements.LastOrDefault();
        }
    }
    public DateTime? ExpirationDateTime
    {
        get
        {
            return EntityStatements == null ? null : EntityStatements.Select(s => s.FederationResult.ValidTo).Where(v => v != null).Min();
        }
    }

    /// <summary>
    /// Validate the trust chain, as described in https://openid.net/specs/openid-federation-1_0.html#name-validating-a-trust-chain.
    ///
    /// - The first (leaf) and last (trust anchor) entity statements are self-signed.
    /// - Every entity statement is issued by the subject of the next one, and signed with one of its keys. It also concerns the leaf, otherwise nothing proves that its keys are trusted by the trust anchor.
    ///
    /// The trust anchor is considered as valid, the caller must check that it is trusted.
    /// </summary>
    /// <returns></returns>
    public OpenidTrustChainValidationResult Validate()
    {
        var validationResult = new OpenidTrustChainValidationResult();
        var currentDateTime = DateTime.UtcNow;
        for (var i = 0; i < EntityStatements.Count; i++)
        {
            var entityStatement = EntityStatements.ElementAt(i);
            if (entityStatement.FederationResult.ValidTo == null || entityStatement.FederationResult.ValidTo < currentDateTime)
                validationResult.AddError(string.Format(Global.EntityStatementIsExpired, entityStatement.FederationResult.Sub));

            var isLast = i == EntityStatements.Count - 1;
            if(i == 0 || isLast)
            {
                if (entityStatement.FederationResult.Iss != entityStatement.FederationResult.Sub)
                    validationResult.AddError(Global.IssuerMustBeEqualsToSubject);

                if (!VerifySignature(entityStatement.Jws, entityStatement.FederationResult))
                    validationResult.AddError(string.Format(Global.EntityStatementSignatureIsInvalid, entityStatement.FederationResult.Sub));
            }

            if(!isLast)
            {
                var nextEntityStatement = EntityStatements.ElementAt(i + 1);
                if (entityStatement.FederationResult.Iss != nextEntityStatement.FederationResult.Sub)
                    validationResult.AddError(Global.SubDifferentToPreviousIssuer);
                if (!VerifySignature(entityStatement.Jws, nextEntityStatement.FederationResult))
                    validationResult.AddError(string.Format(Global.EntityStatementSignatureIsInvalid, entityStatement.FederationResult.Sub));
            }
        }

        return validationResult;
    }

    private bool VerifySignature(string jws, OpenidFederationResult federationResult)
    {
        var signatureKeys = GetSignatureKeys(federationResult);
        if (!signatureKeys.Any()) return false;
        var handler = new JsonWebTokenHandler();
        var validationResult = handler.ValidateToken(jws, new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateLifetime = false,
            ValidateAudience = false,
            IssuerSigningKeys = signatureKeys
        });
        return validationResult.IsValid;
    }

    private static List<JsonWebKey> GetSignatureKeys(OpenidFederationResult federationResult)
    {
        var result = new List<JsonWebKey>();
        foreach (var jsonWebKey in federationResult.Jwks?.JsonWebKeys ?? new List<JsonObject>())
        {
            if (jsonWebKey == null) continue;
            try
            {
                result.Add(new JsonWebKey(jsonWebKey.ToJsonString()).ToSignatureVerificationKey());
            }
            catch (ArgumentException)
            {
                // The key is malformed, it cannot be used to check a signature.
            }
        }

        return result;
    }
}

public class EntityStatement
{
    public EntityStatement(string jws, OpenidFederationResult federationResult)
    {
        Jws = jws;
        FederationResult = federationResult;
    }

    public string Jws { get; private set; } = null!;
    public OpenidFederationResult FederationResult { get; private set; } = null!;
}