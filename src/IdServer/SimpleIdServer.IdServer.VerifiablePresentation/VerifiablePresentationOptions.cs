// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
namespace SimpleIdServer.IdServer.VerifiablePresentation
{
    public class VerifiablePresentationOptions
    {
        public int SlidingExpirationTimeVpOfferMs { get; set; } = 30 * 1000;
        /// <summary>
        /// Decentralized identifiers of the trusted issuers of verifiable credentials.
        /// A verifiable credential issued by any other issuer is rejected : by default no issuer is trusted.
        /// </summary>
        public List<string> TrustedIssuers { get; set; } = new List<string>();

        /// <summary>
        /// Decentralized identifier of the credential issuer of the demonstration.
        /// Its private key is published in the source code (SimpleIdServer.CredentialIssuer.Startup/privatekey.json) : never trust it in production.
        /// </summary>
        public const string DemonstrationIssuer = "did:key:z2dmzD81cgPx8Vki7JbuuMmFYrWPgYoytykUZ3eyqht1j9KbpMAoXtZtunruYnM4gCV65AKAUX2AwEReRhEaf3BRQNJArZPwQdmf9ENZcF8VT13a58WsHeVjJtvAKKPYEibaEfdUxvU7sgxEUTJpjEkq6BJKrRV1JQ1CqhYvGbmJ1WyoUQ";
    }
}
