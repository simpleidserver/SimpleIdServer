// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using NUnit.Framework;
using SimpleIdServer.IdServer.Helpers;
using System.Net;

namespace SimpleIdServer.IdServer.Tests
{
    public class SecurityHelpersFixture
    {
        #region RedirectUriMatcher

        [TestCase("http://localhost:8080", "http://localhost:8080")]
        [TestCase("https://localhost:5006/*", "https://localhost:5006/signin-oidc")]
        [TestCase("https://localhost:5006/*", "https://localhost:5006/signin-oidc?state=1")]
        [TestCase("https://localhost:5001/(.*)/swagger/oauth2-redirect.html", "https://localhost:5001/master/swagger/oauth2-redirect.html")]
        [TestCase("https://*.example.com/callback", "https://app.example.com/callback")]
        public void When_RedirectUri_Is_Registered_Then_It_Is_Allowed(string registeredUrl, string redirectUri)
        {
            Assert.That(RedirectUriMatcher.IsMatch(registeredUrl, redirectUri, false), Is.True);
        }

        [TestCase("http://localhost:8080", "http://localhost:8080/callback")]
        [TestCase("http://localhost:8080", "https://evil.com/?http://localhost:8080")]
        [TestCase("https://localhost:5006/*", "https://evil.com/?https://localhost:5006/")]
        [TestCase("https://localhost:5006/*", "https://localhost:5006.evil.com/")]
        [TestCase("https://localhost:5006/*", "https://localhost:5006@evil.com/")]
        [TestCase("https://client.com/cb", "https://clientxcom/cb")]
        [TestCase("https://*.example.com/callback", "https://evil.com/.example.com/callback")]
        [TestCase("https://*.example.com/callback", "https://evil.com?.example.com/callback")]
        [TestCase("https://localhost:5001/(.*)/swagger/oauth2-redirect.html", "https://evil.com/https://localhost:5001/a/swagger/oauth2-redirect.html")]
        public void When_RedirectUri_Is_Not_Registered_Then_It_Is_Rejected(string registeredUrl, string redirectUri)
        {
            Assert.That(RedirectUriMatcher.IsMatch(registeredUrl, redirectUri, false), Is.False);
        }

        [Test]
        public void When_RedirectUrl_Is_Case_Sensitive_Then_Case_Is_Checked()
        {
            Assert.That(RedirectUriMatcher.IsMatch("https://client.com/Callback", "https://client.com/callback", true), Is.False);
            Assert.That(RedirectUriMatcher.IsMatch("https://client.com/Callback", "https://client.com/callback", false), Is.True);
        }

        #endregion

        #region PublicNetwork

        [TestCase("127.0.0.1")]
        [TestCase("10.1.2.3")]
        [TestCase("172.16.0.1")]
        [TestCase("192.168.1.1")]
        [TestCase("169.254.169.254")]
        [TestCase("100.64.0.1")]
        [TestCase("0.0.0.0")]
        [TestCase("::1")]
        [TestCase("fe80::1")]
        [TestCase("fd00::1")]
        [TestCase("::ffff:127.0.0.1")]
        [TestCase("64:ff9b::a9fe:a9fe")]
        [TestCase("2002:a9fe:a9fe::1")]
        public void When_Address_Is_Not_Public_Then_It_Is_Rejected(string address)
        {
            Assert.That(PublicNetwork.IsPublic(IPAddress.Parse(address)), Is.False);
        }

        [TestCase("8.8.8.8")]
        [TestCase("2001:4860:4860::8888")]
        public void When_Address_Is_Public_Then_It_Is_Accepted(string address)
        {
            Assert.That(PublicNetwork.IsPublic(IPAddress.Parse(address)), Is.True);
        }

        #endregion

        #region SecureCodeGenerator

        [Test]
        public void When_Generate_Codes_Then_They_Are_Random_And_Numeric()
        {
            var firstToken = SecureCodeGenerator.GenerateToken();
            var secondToken = SecureCodeGenerator.GenerateToken();
            var code = SecureCodeGenerator.GenerateNumericCode(6);
            Assert.That(firstToken, Is.Not.EqualTo(secondToken));
            Assert.That(firstToken.Length, Is.GreaterThanOrEqualTo(43));
            Assert.That(code, Has.Length.EqualTo(6));
            Assert.That(code, Does.Match("^[0-9]{6}$"));
            Assert.That(SecureCodeGenerator.AreEqual(code, code), Is.True);
            Assert.That(SecureCodeGenerator.AreEqual(code, code + "0"), Is.False);
        }

        #endregion
    }
}
