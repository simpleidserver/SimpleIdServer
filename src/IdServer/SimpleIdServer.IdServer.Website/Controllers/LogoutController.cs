// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using SimpleIdServer.IdServer.Helpers;
using SimpleIdServer.IdServer.Website.Helpers;

namespace SimpleIdServer.IdServer.Website.Controllers
{
    public class LogoutController : Controller
    {
        private readonly IDistributedCache _distributedCache;
        private readonly IRealmStore _realmStore;
        private readonly ILogoutTokenValidator _logoutTokenValidator;
        private readonly IdServerWebsiteOptions _options;

        public LogoutController(IDistributedCache distributedCache, IRealmStore realmStore, ILogoutTokenValidator logoutTokenValidator, IOptions<IdServerWebsiteOptions> options)
        {
            _distributedCache = distributedCache;
            _realmStore = realmStore;
            _logoutTokenValidator = logoutTokenValidator;
            _options = options.Value;
        }

        [Route("logout")]
        public IActionResult SignOut()
        {
            var redirectUri = Url.Action("OidcSignoutCallback");
            return SignOut(new AuthenticationProperties
            {
                RedirectUri = redirectUri
            }, "oidc");
        }

        [Route("oidccallback")]
        public IActionResult OidcSignoutCallback()
        {
            var redirectUri = "~/";
            if (_options.IsReamEnabled) redirectUri = $"~/{_realmStore.Realm}/clients";
            return SignOut(new AuthenticationProperties
            {
                RedirectUri = Url.Content(redirectUri)
            }, CookieAuthenticationDefaults.AuthenticationScheme);
        }

        [HttpPost]
        [Route("bc-logout")]
        [AllowAnonymous]
        public async Task<IActionResult> BackChannelLogout([FromForm] BackChannelLogoutRequest request, CancellationToken cancellationToken)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.LogoutToken)) return BadRequest();
            // The logout token must be signed by the identity server, otherwise anyone could disconnect any session.
            var sessionId = await _logoutTokenValidator.Validate(request.LogoutToken, cancellationToken);
            if (string.IsNullOrWhiteSpace(sessionId)) return BadRequest();
            await _distributedCache.SetStringAsync(sessionId, "disconnected", cancellationToken);
            return Ok();
        }
    }

    public class BackChannelLogoutRequest
    {
        [FromForm(Name = "logout_token")]
        public string LogoutToken { get; set; }
    }
}
