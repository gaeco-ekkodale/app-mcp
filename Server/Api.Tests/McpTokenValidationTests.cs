// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Claims;

using Gaeco.Mcp.Api.Auth;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>Only a token issued for this service gets in.</summary>
public class McpTokenValidationTests
{
    private const string Issuer = "https://login.example.org/realms/gaeco";

    private static readonly SymmetricSecurityKey Key = new(new byte[32]);

    private static async Task<TokenValidationResult> ValidateAsync(params string[] audiences)
    {
        var claims = new Dictionary<string, object> { ["aud"] = audiences };
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Claims = claims,
            Subject = new ClaimsIdentity([new Claim("preferred_username", "planner")]),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256)
        });

        var parameters = McpTokenValidation.Parameters(
            Issuer, McpTokenValidation.Audiences("app-mcp", "https://mcp.example.org/"));
        parameters.IssuerSigningKey = Key;

        return await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);
    }

    [Theory]
    [InlineData("app-mcp")]
    [InlineData("https://mcp.example.org/mcp")]
    public async Task Accepts_a_token_for_this_service(string audience) =>
        (await ValidateAsync(audience, "account")).IsValid.ShouldBeTrue();

    [Fact]
    public async Task Refuses_a_token_issued_for_other_services()
    {
        // What the PluginHost's user token carries: its own server and the apps the user holds roles of.
        var result = await ValidateAsync("core-plugin-host-server", "core-instance", "account");

        result.IsValid.ShouldBeFalse();
        result.Exception.ShouldBeOfType<SecurityTokenInvalidAudienceException>();
    }
}
