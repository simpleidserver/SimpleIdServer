// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SimpleIdServer.IdServer.Api.Token.Helpers;
using SimpleIdServer.IdServer.Api.Token.TokenProfiles;
using SimpleIdServer.IdServer.Domains;
using SimpleIdServer.IdServer.DTOs;
using SimpleIdServer.IdServer.Exceptions;
using SimpleIdServer.IdServer.Helpers;
using SimpleIdServer.IdServer.Options;
using SimpleIdServer.IdServer.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleIdServer.IdServer.Api.Token.Handlers
{
    public abstract class BaseCredentialsHandler : IGrantTypeHandler
    {
        private readonly IClientAuthenticationHelper _clientAuthenticationHelper;
        private readonly IEnumerable<ITokenProfile> _tokenProfiles;
        private readonly IdServerHostOptions _options;

        public BaseCredentialsHandler(IClientAuthenticationHelper clientAuthenticationHelper, IEnumerable<ITokenProfile> tokenProfiles, IOptions<IdServerHostOptions> options)
        {
            _clientAuthenticationHelper = clientAuthenticationHelper;
            _tokenProfiles = tokenProfiles;
            _options = options.Value;
        }

        public abstract string GrantType { get; }

        public abstract Task<IActionResult> Handle(HandlerContext context, CancellationToken cancellationToken);

        protected IdServerHostOptions Options => _options;

        protected async Task<Client> AuthenticateClient(HandlerContext context, CancellationToken cancellationToken)
        {
            var oauthClient = await _clientAuthenticationHelper.AuthenticateClient(context.Realm, context.Request.HttpHeader, context.Request.RequestData, context.Request.Certificate, context.GetIssuer(), cancellationToken);
            CheckGrantType(oauthClient);
            return oauthClient;
        }

        protected async Task Authenticate(HandlerContext context, Client client, CancellationToken cancellationToken)
        {
            await _clientAuthenticationHelper.AuthenticateClient(client, context.Realm, context.Request.HttpHeader, context.Request.RequestData, context.Request.Certificate, context.GetIssuer(), cancellationToken);
            CheckGrantType(client);
        }

        protected IEnumerable<string> GetScopes(JsonObject previousRequest, HandlerContext context) => GetScopes(previousRequest, context.Request.RequestData);

        protected IEnumerable<string> GetScopes(JsonObject previousRequest, JsonObject newRequest)
        {
            var result = newRequest.GetScopesFromAuthorizationRequest();
            if ((result == null || !result.Any()) && previousRequest != null)
                result = previousRequest.GetScopesFromAuthorizationRequest();
            return result;
        }

        /// <summary>
        /// The token endpoint can only narrow the grant authorized by the end-user, it can never extend it.
        /// https://www.rfc-editor.org/rfc/rfc6749#section-6 and https://www.rfc-editor.org/rfc/rfc8707#section-2.2
        /// Check the requested scopes and resources are part of the authorized grant, and remove from the grant any scope not authorized.
        /// </summary>
        protected static void RestrictToAuthorizedGrant(IEnumerable<string> requestedScopes, IEnumerable<string> requestedResources, JsonObject authorizedRequest, GrantRequest authorizedGrant, GrantRequest grant)
        {
            var authorizedScopes = authorizedGrant.Scopes.Union(authorizedRequest.GetScopesFromAuthorizationRequest()).ToList();
            var unauthorizedScopes = (requestedScopes ?? new List<string>()).Where(s => !authorizedScopes.Contains(s)).ToList();
            if (unauthorizedScopes.Any())
                throw new OAuthException(ErrorCodes.INVALID_SCOPE, string.Format(Global.UnauthorizedScopes, string.Join(",", unauthorizedScopes)));

            var authorizedResources = authorizedRequest.GetResourcesFromAuthorizationRequest()
                .Union(authorizedGrant.Authorizations.SelectMany(a => a.AuthorizedResources ?? new List<AuthorizedResource>()).SelectMany(r => new[] { r.Resource, r.Audience }))
                .Union((authorizedGrant.AuthorizationDetails ?? new List<AuthorizationData>()).SelectMany(d => d.Locations ?? new List<string>()))
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .ToList();
            var unauthorizedResources = (requestedResources ?? new List<string>()).Where(r => !authorizedResources.Contains(r)).ToList();
            if (unauthorizedResources.Any())
                throw new OAuthException(ErrorCodes.INVALID_TARGET, string.Format(Global.UnauthorizedResources, string.Join(",", unauthorizedResources)));

            // The scopes implicitly granted by a resource are kept only when they have been authorized.
            foreach (var authorization in grant.Authorizations.Where(a => !authorizedScopes.Contains(a.Scope)).ToList())
                grant.Authorizations.Remove(authorization);
        }

        /// <summary>
        /// Check the scopes are allowed for the client.
        /// </summary>
        protected static void CheckScopesAreAllowed(Client client, IEnumerable<string> scopes)
        {
            var unauthorizedScopes = scopes.Where(s => s != Config.DefaultScopes.OpenIdScope.Name && (client.Scopes == null || !client.Scopes.Any(sc => sc.Name == s))).ToList();
            if (unauthorizedScopes.Any())
                throw new OAuthException(ErrorCodes.INVALID_SCOPE, string.Format(Global.UnauthorizedScopes, string.Join(",", unauthorizedScopes)));
        }

        protected IEnumerable<string> GetResources(JsonObject previousRequest, HandlerContext context) => GetResources(previousRequest, context.Request.RequestData);

        protected IEnumerable<string> GetResources(JsonObject previousRequest, JsonObject newRequest)
        {
            var result = newRequest.GetResourcesFromAuthorizationRequest();
            if ((result == null || !result.Any()) && previousRequest != null)
                result = previousRequest.GetResourcesFromAuthorizationRequest();
            return result;
        }

        protected IEnumerable<AuthorizedClaim> GetClaims(JsonObject previousRequest, HandlerContext context) => GetClaims(previousRequest, context.Request.RequestData);

        protected IEnumerable<AuthorizedClaim> GetClaims(JsonObject previousRequest, JsonObject newRequest)
        {
            var result = newRequest.GetClaimsFromAuthorizationRequest();
            if ((result == null || !result.Any()) && previousRequest != null)
                result = previousRequest.GetClaimsFromAuthorizationRequest();
            return result;
        }

        protected ICollection<AuthorizationData> GetAuthorizationDetails(JsonObject previousRequest, JsonObject newRequest)
        {
            var result = newRequest.GetAuthorizationDetailsFromAuthorizationRequest();
            if ((result == null || !result.Any()) && previousRequest != null)
                result = previousRequest.GetAuthorizationDetailsFromAuthorizationRequest();
            return result;
        }

        protected void Issue(JsonObject json, string clientId, string realm)
        {
            if(json.ContainsKey(TokenResponseParameters.RefreshToken))
            {

            }

            if(json.ContainsKey(TokenResponseParameters.IdToken))
            {
                Counters.IssueIdToken(clientId, realm, GrantType);
            }

            if(json.ContainsKey(TokenResponseParameters.AccessToken))
            {

            }
        }

        protected void AddTokenProfile(HandlerContext context)
        {
            if(context.DPOPProof != null)
            {
                context.Response.Add(TokenResponseParameters.TokenType, Constants.DPOPHeaderName);
                return;
            }

            _tokenProfiles.First(t => t.Profile == (context.Client.PreferredTokenProfile ?? _options.DefaultTokenProfile)).Enrich(context);
        }

        protected JsonObject BuildResult(HandlerContext context, IEnumerable<string> scopes)
        {
            return new JsonObject
            {
                [TokenResponseParameters.ExpiresIn] = context.Client?.TokenExpirationTimeInSeconds ?? _options.DefaultTokenExpirationTimeInSeconds,
                [TokenResponseParameters.Scope] = string.Join(" ", scopes)
            };
        }

        private void CheckGrantType(Client client)
        {
            if (client.GrantTypes == null || !client.GrantTypes.Contains(GrantType)) throw new OAuthException(ErrorCodes.INVALID_CLIENT, string.Format(Global.BadClientGrantType, GrantType));
        }

        public static IActionResult BuildError(HttpStatusCode httpStatusCode, string error, string errorMessage)
        {
            var jObj = new JsonObject
            {
                [ErrorResponseParameters.Error] = error,
                [ErrorResponseParameters.ErrorDescription] = errorMessage
            };
            return new ContentResult
            {
                ContentType = "application/json",
                Content = jObj.ToString(),
                StatusCode = (int)httpStatusCode
            };
        }
    }
}