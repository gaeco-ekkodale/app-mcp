// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;

using FastEndpoints;

using Gaeco.Mcp.Api.Endpoints;
using Gaeco.Mcp.Api.Options;

using Microsoft.Extensions.Options;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>
/// RFC 9728 discovery: the document an unauthenticated client reads to find Keycloak.
/// </summary>
public class ProtectedResourceMetadataEndpointTests
{
    private static ProtectedResourceMetadataEndpoint Endpoint() =>
        Factory.Create<ProtectedResourceMetadataEndpoint>(
            new OptionsWrapper<McpOptions>(new McpOptions { PublicUrl = "https://mcp.example.org/" }),
            new OptionsWrapper<KeycloakOptions>(new KeycloakOptions
            {
                ServerUrl = "http://keycloak-server:8080",
                Realm = "gaeco",
                Authority = "https://login.example.org/realms/gaeco/"
            }));

    [Fact]
    public async Task Names_the_mcp_endpoint_and_the_public_issuer()
    {
        var endpoint = Endpoint();

        await endpoint.HandleAsync(TestContext.Current.CancellationToken);

        endpoint.HttpContext.Response.StatusCode.ShouldBe(200);
        endpoint.Response.Resource.ShouldBe("https://mcp.example.org/mcp");
        endpoint.Response.AuthorizationServers.ShouldBe(["https://login.example.org/realms/gaeco"]);
        endpoint.Response.BearerMethodsSupported.ShouldBe(["header"]);
        endpoint.Response.ScopesSupported.ShouldBe(["openid", "profile", "mcp"]);
    }

    [Fact]
    public void Keeps_the_snake_case_names_of_the_rfc()
    {
        var json = JsonSerializer.Serialize(
            new ProtectedResourceMetadata
            {
                Resource = "r",
                AuthorizationServers = ["a"],
                BearerMethodsSupported = ["header"],
                ScopesSupported = ["openid"]
            },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldBe(
            """{"resource":"r","authorization_servers":["a"],"bearer_methods_supported":["header"],"scopes_supported":["openid"]}""");
    }

    [Fact]
    public void Answers_on_the_spec_derived_and_the_bare_path_without_authentication()
    {
        var endpoint = Endpoint();

        endpoint.Configure();

        endpoint.Definition.Routes.ShouldBe(
            ["/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-protected-resource"],
            ignoreOrder: true);
        endpoint.Definition.Verbs.ShouldBe(["GET"]);
        endpoint.Definition.AnonymousVerbs.ShouldNotBeNull().ShouldContain("GET");
    }
}
