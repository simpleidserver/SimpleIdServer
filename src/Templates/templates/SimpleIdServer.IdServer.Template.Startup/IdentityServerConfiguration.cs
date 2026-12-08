// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace SimpleIdServer.IdServer.Template.Startup;

public class IdentityServerConfiguration
{
    public string AuthCookieNamePrefix 
    { 
        get; set; 
    }

    public string SessionCookieNamePrefix 
    { 
        get; set; 
    }
    
    public bool IsRealmEnabled 
    { 
        get; set; 
    }
    
    public ClientCertificateMode? ClientCertificateMode 
    { 
        get; set; 
    }
    
    public string Authority 
    { 
        get; set; 
    }
    
    public bool IsForwardedEnabled 
    { 
        get; set; 
    }

    public bool IsFapiEnabled 
    { 
        get; set; 
    }

    public bool ForceHttps 
    { 
        get; set; 
    }

    public string AdminUiUrl
    {
        get; set;
    }

    /// <summary>
    /// When true, the certificates of the servers called by the identity server are not validated.
    /// WARNING : use only for development purposes.
    /// </summary>
    public bool IgnoreCertificateError
    {
        get; set;
    }
}
