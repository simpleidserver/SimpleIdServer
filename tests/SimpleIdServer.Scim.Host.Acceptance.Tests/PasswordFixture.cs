// Copyright (c) SimpleIdServer. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SimpleIdServer.Scim.Domains;
using SimpleIdServer.Scim.Domains.Builders;
using SimpleIdServer.Scim.Persistence;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SimpleIdServer.Scim.Host.Acceptance.Tests
{
    /// <summary>
    /// The passwords must not be stored, returned, logged or deduced from the filters (RFC 7643, sections 4.1.1 and 9.2).
    /// </summary>
    public class PasswordFixture
    {
        private const string UserSchemaId = "urn:ietf:params:scim:schemas:core:2.0:User";
        private const string Password = "Pa55word-Canary";

        public enum UserSchemas
        {
            /// <summary>
            /// Schema loaded by default.
            /// </summary>
            Standard,
            /// <summary>
            /// Schema saved by an old version : the password is declared as readable.
            /// </summary>
            Legacy
        }

        public static IEnumerable<object[]> AllSchemas => Enum.GetValues<UserSchemas>().Select(s => new object[] { s });

        public static IEnumerable<object[]> ForbiddenFilters => new[]
        {
            $"password eq \"{Password}\"",
            "password ne \"a\"",
            "password sw \"Pa\"",
            "password co \"55\"",
            "password ew \"Canary\"",
            "PASSWORD sw \"Pa\"",
            "password pr",
            $"{UserSchemaId}:password sw \"Pa\"",
            "not (password sw \"Pa\")",
            "userName eq \"bob\" and password sw \"Pa\"",
            "password sw \"Pa\" or userName eq \"bob\"",
            "userName eq \"bob\" and (userName pr or password sw \"Pa\")",
            "devices.secret sw \"s\"",
            "devices[secret sw \"s\"]",
            "devices[name eq \"phone\" and secret sw \"s\"]"
        }.SelectMany(f => Enum.GetValues<UserSchemas>().Select(s => new object[] { s, f }));

        [Fact]
        public void When_Standard_Schema_Is_Used_Then_Password_Is_Never_Returned()
        {
            var password = StandardSchemas.UserSchema.GetAttribute("password");

            Assert.Equal(SCIMSchemaAttributeMutabilities.WRITEONLY, password.Mutability);
            Assert.Equal(SCIMSchemaAttributeReturned.NEVER, password.Returned);
        }

        [Theory]
        [MemberData(nameof(AllSchemas))]
        public async Task When_Password_Is_Added_Or_Updated_Then_It_Is_Not_Stored_Returned_Or_Logged(UserSchemas schema)
        {
            using var host = new Host(schema);

            var added = await host.Send(HttpMethod.Post, "/Users", User("bob"));
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
            await AssertNoPassword(added);
            var id = JsonNode.Parse(await added.Content.ReadAsStringAsync())["id"].ToString();

            foreach (var op in new[] { "add", "replace" })
            {
                Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Patch, $"/Users/{id}", Patch(op, "password", Password))).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Patch, $"/Users/{id}", Patch(op, $"{UserSchemaId}:password", Password))).StatusCode);
                var patched = await host.Send(HttpMethod.Patch, $"/Users/{id}", Patch(op, null, new JsonObject { ["password"] = Password, ["title"] = op }));
                Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
                Assert.Equal(op, JsonNode.Parse(await patched.Content.ReadAsStringAsync())["title"].ToString());
                await AssertNoPassword(patched);
            }

            var replacement = User("bob");
            replacement["title"] = "replaced";
            var replaced = await host.Send(HttpMethod.Put, $"/Users/{id}", replacement);
            Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
            await AssertNoPassword(replaced);

            var bulk = await host.Send(HttpMethod.Post, "/Bulk", new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:BulkRequest"),
                ["Operations"] = new JsonArray(new JsonObject { ["method"] = "POST", ["path"] = "/Users", ["bulkId"] = "1", ["data"] = User("alice") })
            });
            Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
            await AssertNoPassword(bulk);

            var users = await host.Send(HttpMethod.Get, "/Users");
            Assert.Equal(2, JsonNode.Parse(await users.Content.ReadAsStringAsync())["totalResults"].GetValue<int>());
            Assert.Empty((await host.FindAttributes(id)).Where(a => a.ValueString == Password || a.ComputedValueIndex == Password));
            Assert.Contains(host.Logs, l => l.Contains("start bulk"));
            Assert.DoesNotContain(host.Logs, l => l.Contains(Password));
        }

        [Theory]
        [MemberData(nameof(AllSchemas))]
        public async Task When_Password_Has_Been_Stored_By_An_Old_Version_Then_It_Is_Not_Returned(UserSchemas schema)
        {
            using var host = new Host(schema);
            var id = await host.AddUserWithStoredPassword("bob");

            foreach (var url in new[]
            {
                "/Users", $"/Users/{id}",
                "/Users?attributes=password", $"/Users/{id}?attributes=password",
                "/Users?attributes=userName,password", $"/Users/{id}?attributes=userName,password",
                "/Users?excludedAttributes=title", $"/Users/{id}?excludedAttributes=title"
            })
            {
                var response = await host.Send(HttpMethod.Get, url);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                await AssertNoPassword(response);
            }
        }

        [Theory]
        [MemberData(nameof(AllSchemas))]
        public async Task When_Password_Has_Been_Stored_By_An_Old_Version_Then_It_Cannot_Be_Guessed_With_Patch_But_Can_Be_Removed(UserSchemas schema)
        {
            using var host = new Host(schema);
            var id = await host.AddUserWithStoredPassword("bob");

            foreach (var value in new[] { Password, "wrong" })
            {
                Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Patch, $"/Users/{id}", Patch("replace", "password", value))).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Patch, $"/Users/{id}", Patch("remove", "password", value))).StatusCode);
            }

            Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Patch, $"/Users/{id}", Patch("remove", "password", null))).StatusCode);
            Assert.DoesNotContain(await host.FindAttributes(id), a => a.FullPath == "password");
        }

        [Theory]
        [MemberData(nameof(ForbiddenFilters))]
        public async Task When_Filter_Uses_An_Unreadable_Attribute_Then_It_Is_Refused(UserSchemas schema, string filter)
        {
            using var host = new Host(schema);
            await host.AddUserWithStoredPassword("bob");

            await AssertInvalidFilter(await host.Send(HttpMethod.Get, $"/Users?filter={Uri.EscapeDataString(filter)}"));
            await AssertInvalidFilter(await host.Send(HttpMethod.Post, "/Users/.search", new JsonObject { ["filter"] = filter }));
        }

        [Theory]
        [MemberData(nameof(AllSchemas))]
        public async Task When_Sort_Or_Projection_Relies_On_An_Unreadable_Attribute_Then_It_Is_Refused(UserSchemas schema)
        {
            using var host = new Host(schema);
            var id = await host.AddUserWithStoredPassword("bob");
            var projection = Uri.EscapeDataString("devices[secret sw \"s\"]");

            await AssertInvalidFilter(await host.Send(HttpMethod.Get, "/Users?sortBy=password"));
            await AssertInvalidFilter(await host.Send(HttpMethod.Get, $"/Users?attributes={projection}"));
            await AssertInvalidFilter(await host.Send(HttpMethod.Get, $"/Users?excludedAttributes={projection}"));
            await AssertInvalidFilter(await host.Send(HttpMethod.Get, $"/Users/{id}?attributes={projection}"));
            await AssertInvalidFilter(await host.Send(HttpMethod.Get, $"/Users/{id}?excludedAttributes={projection}"));
        }

        [Theory]
        [InlineData("userName eq \"bob\"")]
        [InlineData("userName eq \"bob\" and devices.name eq \"phone\"")]
        [InlineData("devices[name eq \"phone\"]")]
        [InlineData("userName eq \"password\" or userName sw \"b\"")]
        public async Task When_Filter_Uses_Readable_Attributes_Then_It_Is_Accepted(string filter)
        {
            using var host = new Host(UserSchemas.Legacy);
            await host.AddUserWithStoredPassword("bob");

            var response = await host.Send(HttpMethod.Get, $"/Users?filter={Uri.EscapeDataString(filter)}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, JsonNode.Parse(await response.Content.ReadAsStringAsync())["totalResults"].GetValue<int>());
        }

        private static async Task AssertNoPassword(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(Password, body);
            Assert.DoesNotContain("\"password\"", body);
        }

        private static async Task AssertInvalidFilter(HttpResponseMessage response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("invalidFilter", body);
            Assert.Contains("cannot be used to filter or sort", body);
        }

        private static JsonObject User(string userName) => new JsonObject
        {
            ["schemas"] = new JsonArray(UserSchemaId),
            ["userName"] = userName,
            ["password"] = Password
        };

        private static JsonObject Patch(string op, string path, JsonNode value)
        {
            var operation = new JsonObject { ["op"] = op };
            if (path != null) operation["path"] = path;
            if (value != null) operation["value"] = value;
            return new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                ["Operations"] = new JsonArray(operation)
            };
        }

        private sealed class Host : IDisposable
        {
            private readonly CustomWebApplicationFactory<Program> _factory;
            private readonly SCIMSchema _userSchema;
            private readonly LogCollector _logs = new LogCollector();

            public Host(UserSchemas schema)
            {
                var builder = SCIMSchemaBuilder.Create(UserSchemaId, "User", SCIMResourceTypes.User, "User Account", true)
                    .AddStringAttribute("userName", caseExact: true, uniqueness: SCIMSchemaAttributeUniqueness.SERVER)
                    .AddStringAttribute("title")
                    .AddComplexAttribute("devices", c =>
                    {
                        c.AddStringAttribute("name");
                        c.AddStringAttribute("secret", mutability: SCIMSchemaAttributeMutabilities.WRITEONLY, returned: SCIMSchemaAttributeReturned.NEVER);
                    }, multiValued: true);
                if (schema == UserSchemas.Legacy) builder.AddStringAttribute("password");
                else
                {
                    var password = StandardSchemas.UserSchema.GetAttribute("password");
                    builder.AddStringAttribute("password", mutability: password.Mutability, returned: password.Returned);
                }

                _userSchema = builder.Build();
                _factory = new CustomWebApplicationFactory<Program>(services =>
                {
                    new ScimBuilder(services)
                        .AddInMemorySchemas(new List<SCIMSchema> { _userSchema, StandardSchemas.GroupSchema })
                        .AddInMemoryAttributeMappings(new List<SCIMAttributeMapping>());
                    services.AddSingleton<ILoggerProvider>(_logs);
                });
            }

            public IEnumerable<string> Logs => _logs.Messages;

            public Task<HttpResponseMessage> Send(HttpMethod method, string url, JsonObject body = null)
            {
                var request = new HttpRequestMessage(method, url);
                if (body != null) request.Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json");
                return _factory.CreateClient().SendAsync(request);
            }

            public Task<List<SCIMRepresentationAttribute>> FindAttributes(string id)
                => _factory.Services.GetRequiredService<ISCIMRepresentationCommandRepository>().FindAttributes(id, CancellationToken.None);

            public async Task<string> AddUserWithStoredPassword(string userName)
            {
                var user = User(userName);
                user["devices"] = new JsonArray(new JsonObject { ["name"] = "phone", ["secret"] = "secret" });
                var response = await Send(HttpMethod.Post, "/Users", user);
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                var id = JsonNode.Parse(await response.Content.ReadAsStringAsync())["id"].ToString();
                var password = new SCIMRepresentationAttribute(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), _userSchema.GetAttribute("password"), UserSchemaId, valueString: Password)
                {
                    RepresentationId = id
                };
                password.ComputeValueIndex();
                await _factory.Services.GetRequiredService<ISCIMRepresentationCommandRepository>().BulkInsert(new[] { password }, id);
                Assert.Contains(await FindAttributes(id), a => a.ValueString == Password);
                return id;
            }

            public void Dispose() => _factory.Dispose();
        }

        private sealed class LogCollector : ILoggerProvider, ILogger
        {
            public ConcurrentQueue<string> Messages { get; } = new ConcurrentQueue<string>();

            public ILogger CreateLogger(string categoryName) => this;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) => Messages.Enqueue($"{formatter(state, exception)} {exception}");

            public void Dispose() { }
        }
    }
}
