// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

namespace SimpleIdServer.CredentialIssuer.Website;

public class DefaultSecurityOptions
{
    public string Issuer { get; set; }
    public string ClientId { get; set; }
    public string ClientSecret { get; set; }
    public string Scope { get; set; }
    public const string DefaultRequiredRole = "SIDS-manager/administrator";
    /// <summary>
    /// Roles (separated by a space) required to access to the website. By default, the administrator role of the identity server is required.
    /// </summary>
    public string? RequiredRole { get; set; }
    public bool IgnoreCertificateError { get; set; }
}
