// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;

using Confluent.Kafka;

namespace Gaeco.Mcp.Api.Options;

/// <summary>
/// Broker-level Kafka settings, shared by every reader.
/// </summary>
/// <remarks>
/// Readers only. This service publishes to no topic. Consumer groups, topics and client tuning are
/// fixed in code; the login is the client of this service (<see cref="Messaging.KafkaLogin"/>).
/// </remarks>
public class KafkaOptions
{
    /// <summary>The configuration section.</summary>
    public const string Kafka = "Kafka";

    /// <summary>The broker address (<c>KAFKA_ADDRESS</c>).</summary>
    [Required]
    public string Address { get; set; } = string.Empty;

    /// <summary>
    /// The token endpoint of the realm, <c>&lt;keycloak&gt;/realms/&lt;realm&gt;/protocol/openid-connect/token</c>,
    /// where the SASL/OAUTHBEARER login gets its token.
    /// </summary>
    [Required]
    public string TokenEndpoint { get; set; } = string.Empty;

    /// <summary><c>SaslPlaintext</c>, or <c>SaslSsl</c> where the broker's listener uses TLS.</summary>
    public SecurityProtocol SecurityProtocol { get; set; } = SecurityProtocol.SaslPlaintext;
}
