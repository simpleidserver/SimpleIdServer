// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.AspNetCore.Authentication.Certificate;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleIdServer.IdServer.Domains;
using SimpleIdServer.IdServer.Exceptions;
using SimpleIdServer.IdServer.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleIdServer.IdServer.Authenticate.Handlers
{
    public class OAuthClientTlsClientAuthenticationHandler : IOAuthClientAuthenticationHandler
    {
        private ILogger<OAuthClientTlsClientAuthenticationHandler> _logger;
        private readonly IOptionsMonitor<CertificateAuthenticationOptions> _certificateOptions;

        public OAuthClientTlsClientAuthenticationHandler(
            ILogger<OAuthClientTlsClientAuthenticationHandler> logger,
            IOptionsMonitor<CertificateAuthenticationOptions> certificateOptions)
        {
            _logger = logger;
            _certificateOptions = certificateOptions;
        }


        public const string AUTH_METHOD = "tls_client_auth";
        public string AuthMethod => "tls_client_auth";

        public Task<bool> Handle(AuthenticateInstruction authenticateInstruction, Client client, string expectedIssuer, CancellationToken cancellationToken, string errorCode = ErrorCodes.INVALID_CLIENT)
        {
            var certificate = authenticateInstruction.Certificate;
            if (certificate == null)throw new OAuthException(errorCode, Global.NoClientCertificate);
            // Trust the same certificate authorities as the MTLS endpoints. By default, they come from the operating system.
            var certificateOptions = _certificateOptions.Get(Constants.DefaultCertificateAuthenticationScheme);
            if (!certificate.IsValid(certificateOptions.ChainTrustValidationMode, certificateOptions.CustomTrustStore))
            {
                _logger.LogError("the certificate is not trusted");
                throw new OAuthException(errorCode, Global.CertificateIsNotTrusted);
            }

            if (!string.IsNullOrWhiteSpace(client.TlsClientAuthSubjectDN) && client.TlsClientAuthSubjectDN != certificate.Subject) throw new OAuthException(errorCode, Global.CertificateSubjectInvalid);
            var subjectAlternative = certificate.GetSubjectAlternativeName();
            if (!string.IsNullOrWhiteSpace(client.TlsClientAuthSanDNS) && !Check(client.TlsClientAuthSanDNS, SubjectAlternativeNameTypes.DNSNAME, subjectAlternative)) throw new OAuthException(errorCode, Global.CertificateSanDnsInvalid);
            if (!string.IsNullOrWhiteSpace(client.TlsClientAuthSanEmail) && !Check(client.TlsClientAuthSanEmail, SubjectAlternativeNameTypes.EMAIL, subjectAlternative)) throw new OAuthException(errorCode, Global.CertificateSanEmailInvalid);
            if (!string.IsNullOrWhiteSpace(client.TlsClientAuthSanIP) && !Check(client.TlsClientAuthSanIP, SubjectAlternativeNameTypes.IPADDRESS, subjectAlternative)) throw new OAuthException(errorCode, Global.CertificateSanIpInvalid);
            return Task.FromResult(true);
        }

        private static bool Check(string value, SubjectAlternativeNameTypes type, List<KeyValuePair<SubjectAlternativeNameTypes, string>> san)
        {
            if (!san.Any(_ => _.Key == type && _.Value == value))
            {
                return false;
            }

            return true;
        }
    }
}
