// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using SimpleIdServer.IdServer.Stores;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimpleIdServer.IdServer.Notification.Gotify.Apis;

public class GotifyConnectionsController
{
    /// <summary>
    /// The endpoint is anonymous (it is called by the mobile application before its enrollment) and each call creates a Gotify user with the administrator account :
    /// the number of connections created by an IP address is limited.
    /// </summary>
    public const int MaxConnectionsPerIpAddress = 10;
    public static readonly TimeSpan ConnectionsPeriod = TimeSpan.FromHours(1);
    private readonly IConfiguration _configuration;
    private readonly Helpers.IHttpClientFactory _httpClientFactory;
    private readonly IGotiySessionStore _gotiySessionStore;
    private readonly ITransactionBuilder _transactionBuilder;
    private readonly IDistributedCache _distributedCache;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public GotifyConnectionsController(
        IConfiguration configuration,
        Helpers.IHttpClientFactory httpClientFactory,
        IGotiySessionStore gotiySessionStore,
        ITransactionBuilder transactionBuilder,
        IDistributedCache distributedCache,
        IHttpContextAccessor httpContextAccessor)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _gotiySessionStore = gotiySessionStore;
        _transactionBuilder = transactionBuilder;
        _distributedCache = distributedCache;
        _httpContextAccessor = httpContextAccessor;
    }

    [HttpPost]
    public async Task<IActionResult> Add(
        [FromRoute] string prefix, 
        [FromBody] AddGotifyConnectionRequest request, 
        CancellationToken cancellationToken)
    {
        if (!await TryRegisterConnection(cancellationToken)) return new StatusCodeResult(StatusCodes.Status429TooManyRequests);
        var newUserName = Guid.NewGuid().ToString();
        var newUserPassword = Guid.NewGuid().ToString();
        using (var httpClient = _httpClientFactory.GetHttpClient())
        {
            using (var transaction = _transactionBuilder.Build())
            {
                // create the user.
                var options = GetOptions();
                var msg = new HttpRequestMessage
                {
                    Method = HttpMethod.Post,
                    RequestUri = new Uri($"{options.BaseUrl}/user"),
                    Content = new StringContent(JsonSerializer.Serialize(new { admin = false, name = newUserName, pass = newUserPassword }), Encoding.UTF8, "application/json")
                };
                msg.Headers.Add("Authorization", $"Basic {Basic(options.AdminLogin, options.AdminPassword)}");
                var httpResult = await httpClient.SendAsync(msg, cancellationToken);
                httpResult.EnsureSuccessStatusCode();
                var basic = Basic(newUserName, newUserPassword);

                // create the simpleidserver application.
                msg = new HttpRequestMessage
                {
                    Method = HttpMethod.Post,
                    RequestUri = new Uri($"{options.BaseUrl}/application"),
                    Content = new StringContent(JsonSerializer.Serialize(new { defaultPriority = 1, name = "SimpleIdServer", description = "SimpleIdServer" }), Encoding.UTF8, "application/json")
                };
                msg.Headers.Add("Authorization", $"Basic {basic}");
                httpResult = await httpClient.SendAsync(msg, cancellationToken);
                httpResult.EnsureSuccessStatusCode();
                var json = await httpResult.Content.ReadAsStringAsync(cancellationToken);
                var applicationToken = JsonObject.Parse(json)["token"].ToString();

                // create the mobile client.
                msg = new HttpRequestMessage
                {
                    Method = HttpMethod.Post,
                    RequestUri = new Uri($"{options.BaseUrl}/client"),
                    Content = new StringContent(JsonSerializer.Serialize(new { name = "MobileClient" }), Encoding.UTF8, "application/json")
                };
                msg.Headers.Add("Authorization", $"Basic {basic}");
                httpResult = await httpClient.SendAsync(msg, cancellationToken);
                httpResult.EnsureSuccessStatusCode();
                json = await httpResult.Content.ReadAsStringAsync(cancellationToken);
                var jObj = JsonObject.Parse(json);
                var clientToken = jObj["token"].ToString();
                _gotiySessionStore.Add(new Domains.GotifySession
                {
                    ClientToken = clientToken,
                    ApplicationToken = applicationToken
                });
                await transaction.Commit(cancellationToken);
                return new OkObjectResult(jObj);
            }
        }
    }

    private async Task<bool> TryRegisterConnection(CancellationToken cancellationToken)
    {
        var ipAddress = _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var key = $"gotifyconnections_{ipAddress}";
        var value = await _distributedCache.GetStringAsync(key, cancellationToken);
        var nbConnections = int.TryParse(value, out var n) ? n : 0;
        if (nbConnections >= MaxConnectionsPerIpAddress) return false;
        await _distributedCache.SetStringAsync(key, (nbConnections + 1).ToString(), new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ConnectionsPeriod
        }, cancellationToken);
        return true;
    }

    static string Basic(string login, string pwd)
        => Convert.ToBase64String(ASCIIEncoding.ASCII.GetBytes(login + ":" + pwd));

    private GotifyOptions GetOptions()
    {
        var section = _configuration.GetSection(typeof(GotifyOptions).Name);
        return section.Get<GotifyOptions>();
    }
}
