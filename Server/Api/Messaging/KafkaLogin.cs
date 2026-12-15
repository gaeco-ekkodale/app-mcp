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

using Gaeco.Mcp.Api.Options;

namespace Gaeco.Mcp.Api.Messaging;

/// <summary>
/// The Kafka login of this service: SASL/OAUTHBEARER with the client credentials of its client
/// <c>app-&lt;name&gt;</c> and the scope <c>kafka</c>.
/// </summary>
/// <remarks>
/// The client id and secret come from <c>KEYCLOAK_CLIENT_ID</c> and <c>KEYCLOAK_CLIENT_SECRET</c>,
/// which the platform sets when it installs the app. The consumer groups start with the client id,
/// because the broker lets a client use only groups with that prefix.
/// </remarks>
public sealed class KafkaLogin
{
    private readonly KafkaOptions _options;

    private KafkaLogin(string clientId, string clientSecret, KafkaOptions options)
    {
        ClientId = clientId;
        ClientSecret = clientSecret;
        _options = options;
    }

    /// <summary>The client id, <c>app-&lt;name&gt;</c>.</summary>
    public string ClientId { get; }

    private string ClientSecret { get; }

    /// <summary>The consumer group of a reader of this service, <c>&lt;client id&gt;.&lt;purpose&gt;</c>.</summary>
    /// <param name="purpose">What the reader reads, e.g. <c>graph</c>.</param>
    public string Group(string purpose) => $"{ClientId}.{purpose}";

    /// <summary>Reads the login from configuration; fails when the client id or secret is missing.</summary>
    /// <param name="configuration">The configuration.</param>
    public static KafkaLogin FromConfiguration(IConfiguration configuration)
    {
        var clientId = configuration["KEYCLOAK_CLIENT_ID"];
        var clientSecret = configuration["KEYCLOAK_CLIENT_SECRET"];

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new InvalidOperationException("KEYCLOAK_CLIENT_ID and KEYCLOAK_CLIENT_SECRET must be set.");

        var options = configuration.GetSection(KafkaOptions.Kafka).Get<KafkaOptions>() ?? new KafkaOptions();

        if (string.IsNullOrWhiteSpace(options.TokenEndpoint))
            throw new InvalidOperationException($"{KafkaOptions.Kafka}:{nameof(KafkaOptions.TokenEndpoint)} must be set.");

        return new KafkaLogin(clientId, clientSecret, options);
    }

    /// <summary>Adds the login to the settings of a consumer or admin client.</summary>
    /// <param name="config">The client settings.</param>
    public void Apply(ClientConfig config)
    {
        config.SecurityProtocol = _options.SecurityProtocol;
        config.SaslMechanism = SaslMechanism.OAuthBearer;
        config.SaslOauthbearerMethod = SaslOauthbearerMethod.Oidc;
        config.SaslOauthbearerTokenEndpointUrl = _options.TokenEndpoint;
        config.SaslOauthbearerClientId = ClientId;
        config.SaslOauthbearerClientSecret = ClientSecret;
        config.SaslOauthbearerScope = "kafka";
    }
}
