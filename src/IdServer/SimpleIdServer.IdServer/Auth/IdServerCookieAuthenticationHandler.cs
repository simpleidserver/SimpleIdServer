// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleIdServer.IdServer.Helpers;
using SimpleIdServer.IdServer.Options;
using SimpleIdServer.IdServer.Stores;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleIdServer.IdServer.Auth
{
    public class IdServerCookieAuthenticationHandler : SignInAuthenticationHandler<CookieAuthenticationOptions>
    {
        private static class AuthenticateResults
        {
            public static AuthenticateResult FailedUnprotectingTicket = AuthenticateResult.Fail("Unprotect ticket failed");
            public static AuthenticateResult MissingSessionId = AuthenticateResult.Fail("SessionId missing");
            public static AuthenticateResult MissingIdentityInSession = AuthenticateResult.Fail("Identity missing in session store");
            public static AuthenticateResult ExpiredTicket = AuthenticateResult.Fail("Ticket expired");
            public static AuthenticateResult NoPrincipal = AuthenticateResult.Fail("No principal.");
        }

        // This should be kept in sync with HttpConnectionDispatcher
        private const string HeaderValueNoCache = "no-cache";
        private const string HeaderValueNoCacheNoStore = "no-cache,no-store";
        private const string HeaderValueEpocDate = "Thu, 01 Jan 1970 00:00:00 GMT";
        private const string SessionIdClaim = "Microsoft.AspNetCore.Authentication.Cookies-SessionId";
        /// <summary>
        /// Name of the authentication property which contains the realm where the ticket has been issued.
        /// </summary>
        public const string RealmTicketItemKey = ".sid.realm";

        private bool _shouldRefresh;
        private bool _signInCalled;
        private bool _signOutCalled;

        private DateTimeOffset? _refreshIssuedUtc;
        private DateTimeOffset? _refreshExpiresUtc;
        private string _sessionKey;
        private Task<AuthenticateResult> _readCookieTask;
        private AuthenticationTicket _refreshTicket;
        private readonly IUserSessionResitory _userSessionResitory;
        private readonly IRealmStore _realmStore;
        private readonly IdServerHostOptions _options;

        /// <summary>
        /// Initializes a new instance of <see cref="CookieAuthenticationHandler"/>.
        /// </summary>
        /// <param name="options">Accessor to <see cref="CookieAuthenticationOptions"/>.</param>
        /// <param name="logger">The <see cref="ILoggerFactory"/>.</param>
        /// <param name="encoder">The <see cref="UrlEncoder"/>.</param>
        /// <param name="clock">The <see cref="ISystemClock"/>.</param>
        public IdServerCookieAuthenticationHandler(
            IUserSessionResitory userSessionResitory, 
            IOptions<IdServerHostOptions> idServerHostOptions,
            IRealmStore realmStore,
            IOptionsMonitor<CookieAuthenticationOptions> options, 
            ILoggerFactory logger, UrlEncoder encoder, ISystemClock clock)
            : base(options, logger, encoder, clock)
        {
            _userSessionResitory = userSessionResitory;
            _options = idServerHostOptions.Value;
            _realmStore = realmStore;
        }

        /// <summary>
        /// The handler calls methods on the events which give the application control at certain points where processing is occurring.
        /// If it is not provided a default instance is supplied which does nothing when the methods are called.
        /// </summary>
        protected new CookieAuthenticationEvents Events
        {
            get { return (CookieAuthenticationEvents)base.Events!; }
            set { base.Events = value; }
        }

        /// <inheritdoc />
        protected override Task InitializeHandlerAsync()
        {
            // Cookies needs to finish the response
            Context.Response.OnStarting(FinishResponseAsync);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Creates a new instance of the events instance.
        /// </summary>
        /// <returns>A new instance of the events instance.</returns>
        protected override Task<object> CreateEventsAsync() => Task.FromResult<object>(new CookieAuthenticationEvents());

        private Task<AuthenticateResult> EnsureCookieTicket()
        {
            // We only need to read the ticket once
            if (_readCookieTask == null)
            {
                _readCookieTask = ReadCookieTicket();
            }

            return _readCookieTask;
        }

        private async Task CheckForRefreshAsync(AuthenticationTicket ticket)
        {
            var currentUtc = Clock.UtcNow;
            var issuedUtc = ticket.Properties.IssuedUtc;
            var expiresUtc = ticket.Properties.ExpiresUtc;
            var allowRefresh = ticket.Properties.AllowRefresh ?? true;
            if (issuedUtc != null && expiresUtc != null && Options.SlidingExpiration && allowRefresh)
            {
                var timeElapsed = currentUtc.Subtract(issuedUtc.Value);
                var timeRemaining = expiresUtc.Value.Subtract(currentUtc);

                var eventContext = new CookieSlidingExpirationContext(Context, Scheme, Options, ticket, timeElapsed, timeRemaining)
                {
                    ShouldRenew = timeRemaining < timeElapsed,
                };
                await Events.CheckSlidingExpiration(eventContext);

                if (eventContext.ShouldRenew)
                {
                    RequestRefresh(ticket);
                }
            }
        }

        private void RequestRefresh(AuthenticationTicket ticket, ClaimsPrincipal replacedPrincipal = null)
        {
            var issuedUtc = ticket.Properties.IssuedUtc;
            var expiresUtc = ticket.Properties.ExpiresUtc;

            if (issuedUtc != null && expiresUtc != null)
            {
                _shouldRefresh = true;
                var currentUtc = Clock.UtcNow;
                _refreshIssuedUtc = currentUtc;
                var timeSpan = expiresUtc.Value.Subtract(issuedUtc.Value);
                _refreshExpiresUtc = currentUtc.Add(timeSpan);
                _refreshTicket = CloneTicket(ticket, replacedPrincipal);
            }
        }

        private static AuthenticationTicket CloneTicket(AuthenticationTicket ticket, ClaimsPrincipal replacedPrincipal)
        {
            var principal = replacedPrincipal ?? ticket.Principal;
            var newPrincipal = new ClaimsPrincipal();
            foreach (var identity in principal.Identities)
            {
                newPrincipal.AddIdentity(identity.Clone());
            }

            var newProperties = new AuthenticationProperties();
            foreach (var item in ticket.Properties.Items)
            {
                newProperties.Items[item.Key] = item.Value;
            }

            return new AuthenticationTicket(newPrincipal, newProperties, ticket.AuthenticationScheme);
        }

        private async Task<AuthenticateResult> ReadCookieTicket()
        {
            var cookieName = GetCookieName();
            var cookie = Options.CookieManager.GetRequestCookie(Context, cookieName!);
            if (string.IsNullOrEmpty(cookie))
            {
                return AuthenticateResult.NoResult();
            }

            var ticket = Options.TicketDataFormat.Unprotect(cookie, GetTlsTokenBinding());
            if (ticket == null)
            {
                return AuthenticateResults.FailedUnprotectingTicket;
            }

            if (Options.SessionStore != null)
            {
                var claim = ticket.Principal.Claims.FirstOrDefault(c => c.Type.Equals(SessionIdClaim));
                if (claim == null)
                {
                    return AuthenticateResults.MissingSessionId;
                }
                // Only store _sessionKey if it matches an existing session. Otherwise we'll create a new one.
                ticket = await Options.SessionStore.RetrieveAsync(claim.Value, Context, Context.RequestAborted);
                if (ticket == null)
                {
                    return AuthenticateResults.MissingIdentityInSession;
                }
                _sessionKey = claim.Value;
            }

            var currentUtc = Clock.UtcNow;
            var expiresUtc = ticket.Properties.ExpiresUtc;
            if (expiresUtc != null && expiresUtc.Value < currentUtc)
            {
                if (Options.SessionStore != null)
                {
                    await Options.SessionStore.RemoveAsync(_sessionKey!, Context, Context.RequestAborted);

                    // Clear out the session key if its expired, so renew doesn't try to use it
                    _sessionKey = null;
                }

                return AuthenticateResults.ExpiredTicket;
            }

            // The ticket is bound to the realm where the user has been authenticated : a cookie copied from another realm is rejected.
            var currentRealm = _realmStore.Realm ?? string.Empty;
            if (!ticket.Properties.Items.TryGetValue(RealmTicketItemKey, out var ticketRealm) || (ticketRealm ?? string.Empty) != currentRealm)
            {
                return AuthenticateResult.Fail("The authentication cookie has not been issued for this realm");
            }

            var sessionId = ticket.Principal.Claims.SingleOrDefault(c => c.Type == JwtRegisteredClaimNames.Sid)?.Value;
            var nameIdentifier = ticket.Principal.Claims.SingleOrDefault(c => c.Type == ClaimTypes.NameIdentifier)?.Value;
            string sessionCookieName = null;
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                sessionCookieName = _options.GetSessionCookieName(_realmStore.Realm, nameIdentifier);
                sessionId = Options.CookieManager.GetRequestCookie(Context, sessionCookieName);
            }

            if(!string.IsNullOrWhiteSpace(sessionId))
            {
                var realm = _realmStore.Realm;
                realm = realm ?? Constants.DefaultRealm;
                var userSession = await _userSessionResitory.GetById(sessionId, realm, CancellationToken.None);
                if (userSession == null || !userSession.IsActive())
                {
                    var cookieOptions = BuildCookieOptions();
                    var properties = new AuthenticationProperties(new Dictionary<string, string>
                    {
                        { Constants.LogoutUserKey, nameIdentifier }
                    });
                    var context = new CookieSigningOutContext(
                        Context,
                        Scheme,
                        Options,
                        properties,
                        cookieOptions);
                    await Events.SigningOut(context);
                    Options.CookieManager.DeleteCookie(
                        Context,
                        GetCookieName()!,
                        context.CookieOptions);
                    if(!string.IsNullOrWhiteSpace(sessionCookieName)) Options.CookieManager.DeleteCookie(Context, sessionCookieName, context.CookieOptions);
                    return AuthenticateResults.ExpiredTicket;
                }
            }

            // Finally we have a valid ticket
            return AuthenticateResult.Success(ticket);
        }

        /// <inheritdoc />
        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var result = await EnsureCookieTicket();
            if (!result.Succeeded)
            {
                return result;
            }

            // We check this before the ValidatePrincipal event because we want to make sure we capture a clean clone
            // without picking up any per-request modifications to the principal.
            await CheckForRefreshAsync(result.Ticket);

            Debug.Assert(result.Ticket != null);
            var context = new CookieValidatePrincipalContext(Context, Scheme, Options, result.Ticket);
            await Events.ValidatePrincipal(context);

            if (context.Principal == null)
            {
                return AuthenticateResults.NoPrincipal;
            }

            if (context.ShouldRenew)
            {
                RequestRefresh(result.Ticket, context.Principal);
            }

            return AuthenticateResult.Success(new AuthenticationTicket(context.Principal, context.Properties, Scheme.Name));
        }

        private CookieOptions BuildCookieOptions()
        {
            var cookieOptions = Options.Cookie.Build(Context);
            // ignore the 'Expires' value as this will be computed elsewhere
            cookieOptions.Expires = null;

            return cookieOptions;
        }

        /// <inheritdoc />
        protected virtual async Task FinishResponseAsync()
        {
            // Only renew if requested, and neither sign in or sign out was called
            if (!_shouldRefresh || _signInCalled || _signOutCalled)
            {
                return;
            }

            var ticket = _refreshTicket;
            if (ticket != null)
            {
                var properties = ticket.Properties;

                if (_refreshIssuedUtc.HasValue)
                {
                    properties.IssuedUtc = _refreshIssuedUtc;
                }

                if (_refreshExpiresUtc.HasValue)
                {
                    properties.ExpiresUtc = _refreshExpiresUtc;
                }

                if (Options.SessionStore != null && _sessionKey != null)
                {
                    await Options.SessionStore.RenewAsync(_sessionKey, ticket, Context, Context.RequestAborted);
                    var principal = new ClaimsPrincipal(
                        new ClaimsIdentity(
                            new[] { new Claim(SessionIdClaim, _sessionKey, ClaimValueTypes.String, Options.ClaimsIssuer) },
                            Scheme.Name));
                    ticket = new AuthenticationTicket(principal, null, Scheme.Name);
                }

                var cookieValue = Options.TicketDataFormat.Protect(ticket, GetTlsTokenBinding());

                var cookieOptions = BuildCookieOptions();
                if (properties.IsPersistent && _refreshExpiresUtc.HasValue)
                {
                    cookieOptions.Expires = _refreshExpiresUtc.Value.ToUniversalTime();
                }


                Options.CookieManager.AppendResponseCookie(
                    Context,
                    GetCookieName()!,
                    cookieValue,
                    cookieOptions);

                await ApplyHeaders(shouldRedirect: false, shouldHonorReturnUrlParameter: false, properties: properties);
            }
        }

        /// <inheritdoc />
        protected override async Task HandleSignInAsync(ClaimsPrincipal user, AuthenticationProperties properties)
        {
            ArgumentNullException.ThrowIfNull(user);

            properties = properties ?? new AuthenticationProperties();

            _signInCalled = true;

            // Process the request cookie to initialize members like _sessionKey.
            await EnsureCookieTicket();
            var cookieOptions = BuildCookieOptions();

            var signInContext = new CookieSigningInContext(
                Context,
                Scheme,
                Options,
                user,
                properties,
                cookieOptions);

            DateTimeOffset issuedUtc;
            if (signInContext.Properties.IssuedUtc.HasValue)
            {
                issuedUtc = signInContext.Properties.IssuedUtc.Value;
            }
            else
            {
                issuedUtc = Clock.UtcNow;
                signInContext.Properties.IssuedUtc = issuedUtc;
            }

            if (!signInContext.Properties.ExpiresUtc.HasValue)
            {
                signInContext.Properties.ExpiresUtc = issuedUtc.Add(Options.ExpireTimeSpan);
            }

            // The cookie can be used only in the realm where the user is authenticated.
            signInContext.Properties.Items[RealmTicketItemKey] = _realmStore.Realm ?? string.Empty;

            await Events.SigningIn(signInContext);

            if (signInContext.Properties.IsPersistent)
            {
                var expiresUtc = signInContext.Properties.ExpiresUtc ?? issuedUtc.Add(Options.ExpireTimeSpan);
                signInContext.CookieOptions.Expires = expiresUtc.ToUniversalTime();
            }

            var ticket = new AuthenticationTicket(signInContext.Principal!, signInContext.Properties, signInContext.Scheme.Name);

            if (Options.SessionStore != null)
            {
                if (_sessionKey != null)
                {
                    // Renew the ticket in cases of multiple requests see: https://github.com/dotnet/aspnetcore/issues/22135
                    await Options.SessionStore.RenewAsync(_sessionKey, ticket, Context, Context.RequestAborted);
                }
                else
                {
                    _sessionKey = await Options.SessionStore.StoreAsync(ticket, Context, Context.RequestAborted);
                }

                var principal = new ClaimsPrincipal(
                    new ClaimsIdentity(
                        new[] { new Claim(SessionIdClaim, _sessionKey, ClaimValueTypes.String, Options.ClaimsIssuer) },
                        Options.ClaimsIssuer));
                ticket = new AuthenticationTicket(principal, null, Scheme.Name);
            }

            var cookieValue = Options.TicketDataFormat.Protect(ticket, GetTlsTokenBinding());

            Options.CookieManager.AppendResponseCookie(
                Context,
                GetCookieName()!,
                cookieValue,
                signInContext.CookieOptions);

            var signedInContext = new CookieSignedInContext(
                Context,
                Scheme,
                signInContext.Principal!,
                signInContext.Properties,
                Options);

            await Events.SignedIn(signedInContext);

            // Only honor the ReturnUrl query string parameter on the login path
            var shouldHonorReturnUrlParameter = Options.LoginPath.HasValue && OriginalPath == Options.LoginPath;
            await ApplyHeaders(shouldRedirect: true, shouldHonorReturnUrlParameter, signedInContext.Properties);
        }

        /// <inheritdoc />
        protected override async Task HandleSignOutAsync(AuthenticationProperties properties)
        {
            properties = properties ?? new AuthenticationProperties();
            var realm = _realmStore.Realm;
            if(properties.Items?.ContainsKey(Constants.RealmKey) == true)
            {
                realm = properties.Items[Constants.RealmKey];
            }

            _signOutCalled = true;
            // Process the request cookie to initialize members like _sessionKey.
            await EnsureCookieTicket();
            var cookieOptions = BuildCookieOptions();
            if (Options.SessionStore != null && _sessionKey != null)
            {
                await Options.SessionStore.RemoveAsync(_sessionKey, Context, Context.RequestAborted);
            }

            var context = new CookieSigningOutContext(
                Context,
                Scheme,
                Options,
                properties,
                cookieOptions);

            await Events.SigningOut(context);

            Options.CookieManager.DeleteCookie(
                Context,
                GetCookieName(realm, Options.Cookie.Name)!,
                context.CookieOptions);

            // Only honor the ReturnUrl query string parameter on the logout path
            var shouldHonorReturnUrlParameter = Options.LogoutPath.HasValue && OriginalPath == Options.LogoutPath;
            await ApplyHeaders(shouldRedirect: true, shouldHonorReturnUrlParameter, context.Properties);
        }

        private async Task ApplyHeaders(bool shouldRedirect, bool shouldHonorReturnUrlParameter, AuthenticationProperties properties)
        {
            Response.Headers.CacheControl = HeaderValueNoCacheNoStore;
            Response.Headers.Pragma = HeaderValueNoCache;
            Response.Headers.Expires = HeaderValueEpocDate;

            if (shouldRedirect && Response.StatusCode == 200)
            {
                // set redirect uri in order:
                // 1. properties.RedirectUri
                // 2. query parameter ReturnUrlParameter (if the request path matches the path set in the options)
                //
                // Absolute uri is not allowed if it is from query string as query string is not
                // a trusted source.
                var redirectUri = properties.RedirectUri;
                if (shouldHonorReturnUrlParameter && string.IsNullOrEmpty(redirectUri))
                {
                    redirectUri = Request.Query[Options.ReturnUrlParameter];
                    if (string.IsNullOrEmpty(redirectUri) || !IsHostRelative(redirectUri))
                    {
                        redirectUri = null;
                    }
                }

                if (redirectUri != null)
                {
                    await Events.RedirectToReturnUrl(
                        new RedirectContext<CookieAuthenticationOptions>(Context, Scheme, Options, properties, redirectUri));
                }
            }
        }

        private static bool IsHostRelative(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            if (path.Length == 1)
            {
                return path[0] == '/';
            }
            return path[0] == '/' && path[1] != '/' && path[1] != '\\';
        }

        /// <inheritdoc />
        protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            var returnUrl = properties.RedirectUri;
            if (string.IsNullOrEmpty(returnUrl))
            {
                returnUrl = OriginalPathBase + OriginalPath + Request.QueryString;
            }
            var accessDeniedUri = Options.AccessDeniedPath + QueryString.Create(Options.ReturnUrlParameter, returnUrl);
            var redirectContext = new RedirectContext<CookieAuthenticationOptions>(Context, Scheme, Options, properties, BuildRedirectUri(accessDeniedUri));
            await Events.RedirectToAccessDenied(redirectContext);
        }

        /// <inheritdoc />
        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            var redirectUri = properties.RedirectUri;
            if (string.IsNullOrEmpty(redirectUri))
            {
                redirectUri = OriginalPathBase + OriginalPath + Request.QueryString;
            }

            var loginPath = Options.LoginPath;
            var realm = _realmStore.Realm;
            if (!string.IsNullOrWhiteSpace(realm))
                loginPath = $"/{realm}{loginPath}";
            var loginUri = loginPath + QueryString.Create(Options.ReturnUrlParameter, redirectUri);
            var redirectContext = new RedirectContext<CookieAuthenticationOptions>(Context, Scheme, Options, properties, BuildRedirectUri(loginUri));
            await Events.RedirectToLogin(redirectContext);
        }

        private string GetTlsTokenBinding()
        {
            var binding = Context.Features.Get<ITlsTokenBindingFeature>()?.GetProvidedTokenBindingId();
            return binding == null ? null : Convert.ToBase64String(binding);
        }

        private string GetCookieName() => GetCookieName(Options.Cookie.Name);

        public string GetCookieName(string cookieName)
        {
            var realm = _realmStore.Realm;
            return GetCookieName(realm, cookieName);
        }

        public static string GetCookieName(string realm, string cookieName)
        {
            if (string.IsNullOrWhiteSpace(realm)) return cookieName;
            return $"{cookieName}.{realm}";
        }
    }
}
