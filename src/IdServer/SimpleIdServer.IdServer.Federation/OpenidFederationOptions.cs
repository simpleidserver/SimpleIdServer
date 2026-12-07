// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

namespace SimpleIdServer.IdServer.Federation;

public class OpenidFederationOptions
{
    /// <summary>
    /// Key Identifier of the signature key, used to sign all the response.
    /// </summary>
    public string TokenSignedKid { get; set; } = Config.DefaultKeys.All.First().KeyId;
    /// <summary>
    /// Enable or disable the OPENID federation.
    /// </summary>
    public bool IsFederationEnabled { get; set; }
    /// <summary>
    /// Organization name.
    /// </summary>
    public string OrganizationName { get; set; } = "SID";
    /// <summary>
    /// Name of the API scopes that a client registered via the federation can obtain.
    /// The identity scopes are always allowed. The other API scopes must be explicitly allowed, because they can give access to the administration API.
    /// </summary>
    public List<string> AllowedApiScopes { get; set; } = new List<string> { Config.DefaultScopes.OfflineAccessScope.Name };
}