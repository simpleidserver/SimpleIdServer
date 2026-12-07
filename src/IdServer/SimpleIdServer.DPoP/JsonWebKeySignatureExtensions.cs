// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.IdentityModel.Tokens;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SimpleIdServer.DPoP
{
    public static class JsonWebKeySignatureExtensions
    {
        /// <summary>
        /// The default <see cref="CryptoProviderFactory"/> shares its signature providers with the whole process.
        /// They must not be shared between keys controlled by different parties.
        /// </summary>
        private static readonly CryptoProviderFactory _cryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false };

        /// <summary>
        /// Build the key used to check a signature, from a JSON Web Key which is not controlled by the server (DPoP proof, JWKS of a client, entity statement etc...).
        ///
        /// When an RSA JSON Web Key contains the parameter 'x5c', Microsoft.IdentityModel checks the signature with the certificate and doesn't verify that its public key matches 'n' and 'e'.
        /// However, the identity of the key (thumbprint and entry in the cache of signature providers) is computed from 'n' and 'e'.
        /// Anyone can therefore publish the public key of someone else with their own certificate, and sign on their behalf.
        ///
        /// The returned key doesn't contain the certificate and its signature providers are never cached.
        /// </summary>
        /// <param name="jwk"></param>
        /// <returns></returns>
        public static JsonWebKey ToSignatureVerificationKey(this JsonWebKey jwk)
        {
            if (jwk == null) throw new ArgumentNullException(nameof(jwk));
            var result = new JsonWebKey
            {
                Kty = jwk.Kty,
                KeyId = jwk.KeyId,
                Use = jwk.Use,
                Alg = jwk.Alg,
                N = jwk.N,
                E = jwk.E,
                Crv = jwk.Crv,
                X = jwk.X,
                Y = jwk.Y,
                K = jwk.K,
                CryptoProviderFactory = _cryptoProviderFactory
            };
            // There is no ambiguity when the public key is only present in the certificate.
            if (jwk.Kty == JsonWebAlgorithmsKeyTypes.RSA && string.IsNullOrEmpty(jwk.N) && string.IsNullOrEmpty(jwk.E)) SetPublicKeyFromCertificate(jwk, result);
            return result;
        }

        private static void SetPublicKeyFromCertificate(JsonWebKey source, JsonWebKey target)
        {
            var x5c = source.X5c?.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(x5c)) return;
            try
            {
                using (var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(x5c)))
                using (var rsa = certificate.GetRSAPublicKey())
                {
                    if (rsa == null) return;
                    var parameters = rsa.ExportParameters(false);
                    target.N = Base64UrlEncoder.Encode(parameters.Modulus);
                    target.E = Base64UrlEncoder.Encode(parameters.Exponent);
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is CryptographicException)
            {
                // The certificate is malformed : there is no public key and the signature cannot be checked.
            }
        }
    }
}
