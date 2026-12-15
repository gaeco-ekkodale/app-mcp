// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Confluent.Kafka;

using Gaeco.Mcp.Api.Messaging;

using Microsoft.Extensions.Configuration;

using Shouldly;

namespace Gaeco.Mcp.Api.Tests;

/// <summary>The Kafka login comes from the client the platform sets up for this service.</summary>
public class KafkaLoginTests
{
    private static IConfiguration Configuration(string? clientId, string? clientSecret) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KEYCLOAK_CLIENT_ID"] = clientId,
                ["KEYCLOAK_CLIENT_SECRET"] = clientSecret,
                ["Kafka:Address"] = "broker:29092",
                ["Kafka:TokenEndpoint"] = "http://keycloak/realms/gaeco/protocol/openid-connect/token"
            })
            .Build();

    [Theory]
    [InlineData(null, "secret")]
    [InlineData("app-mcp", null)]
    [InlineData("app-mcp", " ")]
    public void The_start_fails_without_client_id_or_secret(string? clientId, string? clientSecret)
    {
        Should.Throw<InvalidOperationException>(() => KafkaLogin.FromConfiguration(Configuration(clientId, clientSecret)));
    }

    [Fact]
    public void Logs_in_with_the_client_credentials_and_the_scope_kafka()
    {
        var login = KafkaLogin.FromConfiguration(Configuration("app-mcp", "secret"));
        var config = new ConsumerConfig();

        login.Apply(config);

        config.SecurityProtocol.ShouldBe(SecurityProtocol.SaslPlaintext);
        config.SaslMechanism.ShouldBe(SaslMechanism.OAuthBearer);
        config.SaslOauthbearerMethod.ShouldBe(SaslOauthbearerMethod.Oidc);
        config.SaslOauthbearerClientId.ShouldBe("app-mcp");
        config.SaslOauthbearerClientSecret.ShouldBe("secret");
        config.SaslOauthbearerScope.ShouldBe("kafka");
        config.SaslOauthbearerTokenEndpointUrl.ShouldBe("http://keycloak/realms/gaeco/protocol/openid-connect/token");
    }

    [Fact]
    public void Consumer_groups_start_with_the_client_id()
    {
        KafkaLogin.FromConfiguration(Configuration("app-mcp", "secret")).Group("graph").ShouldBe("app-mcp.graph");
    }
}
