// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
namespace SimpleIdServer.IdServer.Helpers
{
    public interface IHttpClientFactory
    {
        HttpClient GetHttpClient();
        HttpClient GetHttpClient(HttpClientHandler handler);
    }

    public class HttpClientFactory : IHttpClientFactory
    {
        private readonly bool _ignoreCertificateError;

        public HttpClientFactory() : this(false)
        {
        }

        /// <param name="ignoreCertificateError">When true, the server certificate is not validated. WARNING : use only for development purposes.</param>
        public HttpClientFactory(bool ignoreCertificateError)
        {
            _ignoreCertificateError = ignoreCertificateError;
        }

        public HttpClient GetHttpClient()
        {
            var handler = new HttpClientHandler();
            if (_ignoreCertificateError)
            {
                handler.ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => {
                    return true;
                };
            }

            return new HttpClient(handler);
        }

        public HttpClient GetHttpClient(HttpClientHandler handler) => new HttpClient(handler);
    }
}
