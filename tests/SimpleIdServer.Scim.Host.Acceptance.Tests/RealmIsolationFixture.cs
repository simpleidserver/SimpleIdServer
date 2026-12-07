// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleIdServer.Scim.Domains;
using SimpleIdServer.Scim.Persistence;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SimpleIdServer.Scim.Host.Acceptance.Tests
{
    /// <summary>
    /// When the realms are enabled, a client must never reach the representations of a realm it doesn't own.
    /// </summary>
    public class RealmIsolationFixture : IDisposable
    {
        private const string OwnerA = "owner-a";
        private const string OwnerB = "owner-b";
        private readonly CustomWebApplicationFactory<Program> _factory;

        public RealmIsolationFixture()
        {
            _factory = new CustomWebApplicationFactory<Program>(services =>
            {
                new ScimBuilder(services)
                    .EnableRealm()
                    .AddInMemoryRealms(new List<Realm>
                    {
                        new Realm { Name = "company-a", Owner = OwnerA },
                        new Realm { Name = "company-b", Owner = OwnerB }
                    });
                services.AddAuthentication(OwnerAuthenticationHandler.Scheme)
                    .AddScheme<AuthenticationSchemeOptions, OwnerAuthenticationHandler>(OwnerAuthenticationHandler.Scheme, _ => { });
            });
        }

        // The route value is bound to 'null' when the segment only contains whitespaces.
        public static IEnumerable<object[]> BlankRealms => new[] { "%20", "%09", "%20%20", "%0B", "%C2%A0", "%E3%80%80" }.Select(r => new object[] { r });

        public static IEnumerable<object[]> BlankRealmsAndCallers => BlankRealms.SelectMany(r => new[] { new object[] { r[0], OwnerA }, new object[] { r[0], null } });

        [Fact]
        public async Task When_Realm_Is_Owned_Then_Representations_Can_Be_Managed()
        {
            var id = await AddUser("company-b", OwnerB, "bob");

            Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/company-b/Users/{id}", OwnerB)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Patch, $"/company-b/Users/{id}", OwnerB, PatchDisplayName("updated"))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/company-b/Users/{id}", OwnerB, User("bob", "replaced"))).StatusCode);
            Assert.Equal(1, await CountUsers("company-b", OwnerB));
            Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"/company-b/Users/{id}", OwnerB)).StatusCode);
        }

        [Fact]
        public async Task When_Realm_Is_Owned_Then_Bulk_Operations_Are_Executed()
        {
            var response = await Send(HttpMethod.Post, "/company-a/Bulk", OwnerA, Bulk("POST", "/company-a/Users", User("alice")));

            Assert.Equal(HttpStatusCode.Created, await BulkStatus(response));
            Assert.Equal(1, await CountUsers("company-a", OwnerA));
        }

        [Fact]
        public async Task When_Realm_Is_Not_Owned_Then_Access_Is_Refused()
        {
            var id = await AddUser("company-b", OwnerB, "bob");

            Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/company-b/Users", OwnerA)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, $"/company-b/Users/{id}", OwnerA)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/company-a/Users/{id}", OwnerA)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/unknown/Users", OwnerA)).StatusCode);
        }

        [Theory]
        [MemberData(nameof(BlankRealmsAndCallers))]
        public async Task When_Realm_Is_Blank_Then_Representations_Cannot_Be_Read(string realm, string owner)
        {
            var id = await AddUser("company-b", OwnerB, "bob");

            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/{realm}/Users", owner)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"/{realm}/Users/.search", owner, new JsonObject())).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/{realm}/Users/{id}", owner)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/{realm}/Groups", owner)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/{realm}/CustomUsers", owner)).StatusCode);
        }

        [Theory]
        [MemberData(nameof(BlankRealmsAndCallers))]
        public async Task When_Realm_Is_Blank_Then_Representations_Cannot_Be_Modified(string realm, string owner)
        {
            var id = await AddUser("company-b", OwnerB, "bob");

            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"/{realm}/Users", owner, User("mallory"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Put, $"/{realm}/Users/{id}", owner, User("bob", "hacked"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Patch, $"/{realm}/Users/{id}", owner, PatchDisplayName("hacked"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Delete, $"/{realm}/Users/{id}", owner)).StatusCode);

            await AssertUserIsUntouched(id);
        }

        [Theory]
        [MemberData(nameof(BlankRealms))]
        public async Task When_Realm_Is_Blank_Then_Bulk_Operations_Are_Refused(string realm)
        {
            var id = await AddUser("company-b", OwnerB, "bob");

            // The realm of an operation comes from the URL of the bulk request, not from the path of the operation : both are checked.
            foreach (var path in new[] { $"/company-b/Users/{id}", $"/{Uri.UnescapeDataString(realm)}/Users/{id}" })
            {
                foreach (var bulkRealm in new[] { realm, "company-a", "company-b" })
                {
                    var patch = await Send(HttpMethod.Post, $"/{bulkRealm}/Bulk", OwnerA, Bulk("PATCH", path, PatchDisplayName("hacked")));
                    Assert.Contains(await BulkStatus(patch), new[] { HttpStatusCode.NotFound, HttpStatusCode.Unauthorized });
                    var delete = await Send(HttpMethod.Post, $"/{bulkRealm}/Bulk", OwnerA, Bulk("DELETE", path));
                    Assert.Contains(await BulkStatus(delete), new[] { HttpStatusCode.NotFound, HttpStatusCode.Unauthorized });
                }
            }

            await AssertUserIsUntouched(id);
        }

        [Fact]
        public async Task When_Members_Belong_To_The_Same_Realm_Then_References_Are_Propagated()
        {
            var user = await AddUser("company-a", OwnerA, "alice");
            var child = await AddGroup("company-a", OwnerA, "child", user);
            var parent = await AddGroup("company-a", OwnerA, "parent", child);

            Assert.Equal(new[] { "child:direct", "parent:indirect" }, await GetGroups("company-a", OwnerA, user));

            await Send(HttpMethod.Patch, $"/company-a/Groups/{parent}", OwnerA, PatchDisplayName("renamed"));
            Assert.Equal(new[] { "child:direct", "renamed:indirect" }, await GetGroups("company-a", OwnerA, user));

            await Send(HttpMethod.Patch, $"/company-a/Users/{user}", OwnerA, PatchDisplayName("renamed"));
            var member = Assert.Single(await GetMembers("company-a", OwnerA, child));
            Assert.Equal("renamed", member["display"].ToString());
            Assert.Equal("User", member["type"].ToString());

            await Send(HttpMethod.Delete, $"/company-a/Groups/{parent}", OwnerA);
            Assert.Equal(new[] { "child:direct" }, await GetGroups("company-a", OwnerA, user));
        }

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        public async Task When_Member_Belongs_To_Another_Realm_Then_It_Is_Considered_As_Unknown(string method)
        {
            var bob = await AddUser("company-b", OwnerB, "bob");

            var group = await AddMember(method, bob);

            Assert.Empty(await GetGroups("company-b", OwnerB, bob));
            var member = Assert.Single(await GetMembers("company-a", OwnerA, group));
            var unknownMember = Assert.Single(await GetMembers("company-a", OwnerA, await AddMember(method, Guid.NewGuid().ToString())));
            Assert.Equal(unknownMember.Select(m => m.Key), member.Select(m => m.Key));
        }

        [Theory]
        [InlineData("POST")]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        public async Task When_Nested_Group_Belongs_To_Another_Realm_Then_Its_Members_Are_Not_Updated(string method)
        {
            var bob = await AddUser("company-b", OwnerB, "bob");
            var groupB = await AddGroup("company-b", OwnerB, "group-b", bob);

            await AddMember(method, groupB);

            Assert.Equal(new[] { "group-b:direct" }, await GetGroups("company-b", OwnerB, bob));
        }

        [Fact]
        public async Task When_Parent_Group_Belongs_To_Another_Realm_Then_It_Is_Not_Propagated()
        {
            var bob = await AddUser("company-b", OwnerB, "bob");
            var groupB = await AddGroup("company-b", OwnerB, "group-b");
            await AddGroup("company-a", OwnerA, "Administrators", groupB);

            await Send(HttpMethod.Patch, $"/company-b/Groups/{groupB}", OwnerB, PatchMember(bob));

            Assert.Equal(new[] { "group-b:direct" }, await GetGroups("company-b", OwnerB, bob));
        }

        [Fact]
        public async Task When_Member_Of_Another_Realm_Is_Renamed_Then_Its_Name_Is_Not_Disclosed()
        {
            var alice = await AddUser("company-a", OwnerA, "alice");
            var group = await AddGroup("company-a", OwnerA, "group-a", alice);
            await MoveToRealm(alice, "company-a", "company-b");

            await Send(HttpMethod.Patch, $"/company-b/Users/{alice}", OwnerB, PatchDisplayName("secret"));

            var member = Assert.Single(await GetMembers("company-a", OwnerA, group));
            Assert.DoesNotContain("secret", member.ToJsonString());
        }

        [Fact]
        public async Task When_Reference_To_Another_Realm_Already_Exists_Then_It_Can_Only_Be_Removed()
        {
            // References created before the isolation was enforced.
            var alice = await AddUser("company-a", OwnerA, "alice");
            var group = await AddGroup("company-a", OwnerA, "group-a", alice);
            await MoveToRealm(alice, "company-a", "company-b");

            await Send(HttpMethod.Patch, $"/company-a/Groups/{group}", OwnerA, PatchDisplayName("Administrators"));
            await AddGroup("company-a", OwnerA, "parent", group);
            Assert.Equal(new[] { "group-a:direct" }, await GetGroups("company-b", OwnerB, alice));

            await Send(HttpMethod.Delete, $"/company-a/Groups/{group}", OwnerA);
            Assert.Empty(await GetGroups("company-b", OwnerB, alice));
        }

        public void Dispose() => _factory.Dispose();

        private async Task<string> AddMember(string method, string memberId)
        {
            if (method == "POST") return await AddGroup("company-a", OwnerA, "Administrators", memberId);
            var id = await AddGroup("company-a", OwnerA, "Administrators");
            var body = method == "PUT" ? Group("Administrators", memberId) : PatchMember(memberId);
            var response = await Send(new HttpMethod(method), $"/company-a/Groups/{id}", OwnerA, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return id;
        }

        private async Task<string> AddGroup(string realm, string owner, string displayName, string memberId = null)
        {
            var response = await Send(HttpMethod.Post, $"/{realm}/Groups", owner, Group(displayName, memberId));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return JsonNode.Parse(await response.Content.ReadAsStringAsync())["id"].ToString();
        }

        private async Task<List<string>> GetGroups(string realm, string owner, string userId)
        {
            var groups = await GetAttribute($"/{realm}/Users/{userId}", owner, "groups");
            return groups.Select(g => $"{g["display"]}:{g["type"]}").OrderBy(g => g).ToList();
        }

        private Task<List<JsonObject>> GetMembers(string realm, string owner, string groupId) => GetAttribute($"/{realm}/Groups/{groupId}", owner, "members");

        private async Task<List<JsonObject>> GetAttribute(string url, string owner, string name)
        {
            var response = await Send(HttpMethod.Get, url, owner);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var values = JsonNode.Parse(await response.Content.ReadAsStringAsync())[name] as JsonArray;
            return values == null ? new List<JsonObject>() : values.Select(v => v.AsObject()).ToList();
        }

        private async Task MoveToRealm(string id, string sourceRealm, string targetRealm)
        {
            var repository = _factory.Services.GetRequiredService<ISCIMRepresentationCommandRepository>();
            var representation = await repository.Get(sourceRealm, id);
            representation.RealmName = targetRealm;
            await repository.Update(representation);
        }

        private async Task AssertUserIsUntouched(string id)
        {
            var response = await Send(HttpMethod.Get, $"/company-b/Users/{id}", OwnerB);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var user = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("original", user["displayName"].ToString());
            Assert.Equal(1, await CountUsers("company-b", OwnerB));
        }

        private async Task<string> AddUser(string realm, string owner, string userName)
        {
            var response = await Send(HttpMethod.Post, $"/{realm}/Users", owner, User(userName));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return JsonNode.Parse(await response.Content.ReadAsStringAsync())["id"].ToString();
        }

        private async Task<int> CountUsers(string realm, string owner)
        {
            var response = await Send(HttpMethod.Get, $"/{realm}/Users?count=10", owner);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonNode.Parse(await response.Content.ReadAsStringAsync())["totalResults"].GetValue<int>();
        }

        private static async Task<HttpStatusCode> BulkStatus(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            return (HttpStatusCode)json["Operations"][0]["status"]["code"].GetValue<int>();
        }

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, string owner, JsonObject body = null)
        {
            var request = new HttpRequestMessage(method, url);
            if (owner != null) request.Headers.Add(OwnerAuthenticationHandler.HeaderName, owner);
            if (body != null) request.Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json");
            return _factory.CreateClient().SendAsync(request);
        }

        private static JsonObject User(string userName, string displayName = "original") => new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:User", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"),
            ["userName"] = userName,
            ["displayName"] = displayName,
            ["employeeNumber"] = "number"
        };

        private static JsonObject PatchDisplayName(string displayName) => new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
            ["Operations"] = new JsonArray(new JsonObject { ["op"] = "replace", ["path"] = "displayName", ["value"] = displayName })
        };

        private static JsonObject Group(string displayName, string memberId = null)
        {
            var group = new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:Group"),
                ["displayName"] = displayName
            };
            if (memberId != null) group["members"] = new JsonArray(new JsonObject { ["value"] = memberId });
            return group;
        }

        private static JsonObject PatchMember(string memberId) => new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
            ["Operations"] = new JsonArray(new JsonObject { ["op"] = "add", ["path"] = "members", ["value"] = new JsonArray(new JsonObject { ["value"] = memberId }) })
        };

        private static JsonObject Bulk(string method, string path, JsonObject data = null)
        {
            var operation = new JsonObject { ["method"] = method, ["path"] = path, ["bulkId"] = "1" };
            if (data != null) operation["data"] = data;
            return new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:BulkRequest"),
                ["Operations"] = new JsonArray(operation)
            };
        }

        private class OwnerAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
        {
            public new const string Scheme = "Owner";
            public const string HeaderName = "X-Owner";

            public OwnerAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (!Request.Headers.TryGetValue(HeaderName, out var owner)) return Task.FromResult(AuthenticateResult.NoResult());
                var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, owner.ToString()) }, Scheme);
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
            }
        }
    }
}
