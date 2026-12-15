// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints;

using Gaeco.Access.Projection;
using Gaeco.Graph.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;

using Gaeco.Mcp.Api.Auth;
using Gaeco.Mcp.Api.Endpoints;
using Gaeco.Mcp.Api.Messaging;
using Gaeco.Mcp.Api.Options;
using Gaeco.Mcp.Api.Services;
using Gaeco.Mcp.Api.Tools;
using Gaeco.Mcp.Domain.Repositories;
using Gaeco.Mcp.Infrastructure;
using Gaeco.Mcp.Infrastructure.Options;
using Gaeco.Mcp.Infrastructure.Repositories;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

#region Options

builder.Services.AddOptions<PostgresOptions>()
    .Bind(configuration.GetSection(PostgresOptions.Postgres))
    .ValidateDataAnnotations();

builder.Services.AddOptions<ArcadeDbOptions>()
    .Bind(configuration.GetSection(ArcadeDbOptions.SectionName))
    .ValidateDataAnnotations();

builder.Services.AddOptions<QueryOptions>()
    .Bind(configuration.GetSection(QueryOptions.SectionName))
    .ValidateDataAnnotations();

builder.Services.AddOptions<KafkaOptions>()
    .Bind(configuration.GetSection(KafkaOptions.Kafka))
    .ValidateDataAnnotations();

builder.Services.AddOptions<KeycloakOptions>()
    .Bind(configuration.GetSection(KeycloakOptions.Keycloak))
    .ValidateDataAnnotations();

builder.Services.AddOptions<McpOptions>()
    .Bind(configuration.GetSection(McpOptions.SectionName))
    .ValidateDataAnnotations();

builder.Services.AddOptions<DevelopmentOptions>()
    .Bind(configuration.GetSection(DevelopmentOptions.SectionName));

var development = configuration.GetSection(DevelopmentOptions.SectionName).Get<DevelopmentOptions>()
    ?? new DevelopmentOptions();

// Refused rather than warned about. A switch that turns authentication off is only safe if it
// cannot be left on by accident, and a warning in a log nobody reads is not that.
if (development.BypassAuthentication)
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "Development:BypassAuthentication only works when " +
            $"ASPNETCORE_ENVIRONMENT is Development; it is '{builder.Environment.EnvironmentName}'.");
    }

    // The environment name alone is not enough, and this is not hypothetical: the platform runs
    // its local stack with ASPNETCORE_ENVIRONMENT=Development, so a switch that only checked the
    // name would be on inside a container that publishes a port. A container is never the place
    // for either of these, whatever it calls its environment - the switches live in
    // launchSettings.json, which no image contains.
    if (string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
            "true", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            "Development:BypassAuthentication is refused in a " +
            "container. Run the service with `dotnet run` if you need it.");
    }
}

#endregion

#region Data access

// The ingest context connects as the owner and therefore writes past the row level security.
// The tools never touch it: they go through IReaderSessionStore, which connects as mcp_reader.
builder.Services.AddDbContext<McpDbContext>((provider, options) =>
{
    var postgres = provider.GetRequiredService<IOptions<PostgresOptions>>().Value;
    options.UseNpgsql(postgres.OwnerConnectionString);
});

builder.Services.AddScoped<IDatabaseBootstrapper, DatabaseBootstrapper>();

builder.Services.AddSingleton<IProjectionIdentityProvider, ProjectionIdentityProvider>();
builder.Services.AddScoped<ICatalogRepository, CatalogRepository>();
builder.Services.AddScoped<ISchemaQueries, SchemaQueries>();
builder.Services.AddScoped<IViewGenerator, ViewGenerator>();

// One store for the whole process: it holds the pinned connection of every live conversation.
builder.Services.AddSingleton<IReaderSessionStore, ReaderSessionStore>();

builder.Services.AddHttpClient<IGraphStore, ArcadeGraphStore>();

#endregion

#region Application services

builder.Services.AddHttpContextAccessor();

// The groups claim resolves against the user groups of the access projection (see Ingest).
builder.Services.AddSingleton<IUserGroupProvider, UserGroupProvider>();

if (development.BypassAuthentication)
{
    builder.Services.AddSingleton<ICallerContextFactory, DevelopmentCallerContextFactory>();
}
else
{
    builder.Services.AddSingleton<ICallerContextFactory, CallerContextFactory>();
}

// The use cases assigned to this service (the graph projection's topics); the tools work in these only.
builder.Services.AddSingleton<IAssignedUseCases, AssignedUseCases>();

builder.Services.AddScoped<IQueryService, QueryService>();
builder.Services.AddSingleton<IResultFilter, ResultFilter>();

// One instance: IViewRefresh for the ingest and the hosted service that regenerates the views.
builder.Services.AddSingleton<ViewRefreshScheduler>();
builder.Services.AddSingleton<IViewRefresh>(provider => provider.GetRequiredService<ViewRefreshScheduler>());

#endregion

#region Authentication

// A resource server and nothing more. It validates tokens; it does not issue them, and it holds no
// login of its own. Clients that have never seen this server before are pointed at Keycloak by the
// protected resource metadata below.
var keycloak = configuration.GetSection(KeycloakOptions.Keycloak).Get<KeycloakOptions>()
    ?? throw new InvalidOperationException("Keycloak configuration is missing.");

var mcpOptions = configuration.GetSection(McpOptions.SectionName).Get<McpOptions>()
    ?? throw new InvalidOperationException("Mcp configuration is missing.");

// Where the WWW-Authenticate challenge points a client; McpRoutes explains why it has this shape.
var resourceMetadataUrl = McpRoutes.ResourceMetadataUrl(mcpOptions.PublicUrl);
var challengeScope = string.Join(' ', McpTokenValidation.ScopesSupported);

// Every reader logs in as the client of this service (KEYCLOAK_CLIENT_ID, KEYCLOAK_CLIENT_SECRET;
// the start fails without them) and uses consumer groups <client id>.<purpose>. The client id is
// also the audience a token needs here.
var kafkaLogin = KafkaLogin.FromConfiguration(configuration);

builder.Services.AddAuthorization();

if (!development.BypassAuthentication)
{
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Two addresses, on purpose. The metadata - the signing keys - is fetched container to
        // container; the issuer is the address the person logged in through, which behind a
        // container network is a different string entirely.
        options.Authority = keycloak.PublicAuthority;
        options.MetadataAddress = keycloak.MetadataAddress;
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();

        // Only tokens issued for this service: see McpTokenValidation.
        options.TokenValidationParameters = McpTokenValidation.Parameters(
            keycloak.PublicAuthority,
            McpTokenValidation.Audiences(kafkaLogin.ClientId, mcpOptions.PublicUrl));

        options.Events = new JwtBearerEvents
        {
            // RFC 9728. This is what lets a client that has never met this server discover where to
            // authenticate, which is how an external client such as Claude gets in at all.
            OnChallenge = context =>
            {
                context.Response.Headers.Append(
                    "WWW-Authenticate", $"Bearer resource_metadata=\"{resourceMetadataUrl}\", scope=\"{challengeScope}\"");

                return Task.CompletedTask;
            }
        };
    });
}

#endregion

#region MCP

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new ModelContextProtocol.Protocol.Implementation
        {
            Name = mcpOptions.ServerName,
            Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0.0"
        };

        options.ServerInstructions = mcpOptions.Instructions;
    })
    .WithHttpTransport()
    .WithTools<GaecoTools>();

#endregion

#region Ingest

builder.Services.AddSingleton(kafkaLogin);

// The guidelines and ontologies (Gaeco.Guideline.Projection, Gaeco.Ontology.Projection): the
// packages keep them in McpDbContext with their read position; the ingest services derive the
// catalogue in the transaction of each batch.
var kafka = configuration.GetSection(KafkaOptions.Kafka).Get<KafkaOptions>();
builder.Services.AddGuidelineProjection<McpDbContext>(o =>
{
    o.ConsumerGroup = kafkaLogin.Group("guidelines");
    o.BootstrapServers = kafka?.Address;
    o.ConfigureKafka = kafkaLogin.Apply;
});
builder.Services.AddGuidelineProjectionHandler<GuidelineIngestService>();

builder.Services.AddOntologyProjection<McpDbContext>(o =>
{
    o.ConsumerGroup = kafkaLogin.Group("ontology");
    o.BootstrapServers = kafka?.Address;
    o.ConfigureKafka = kafkaLogin.Apply;
});
builder.Services.AddOntologyProjectionHandler<OntologyIngestService>();

// The access rights and user groups (Gaeco.Access.Projection): the package consumes both topics of
// its contract and keeps them in McpDbContext, with its read position in the same database. A new
// database replays the topics through the empty checkpoint, not through a new group.
builder.Services.AddAccessProjection<McpDbContext>(o =>
{
    o.ConsumerGroup = kafkaLogin.Group("access");
    o.BootstrapServers = kafka?.Address;
    o.ConfigureKafka = kafkaLogin.Apply;
});
// Rebuilds visible_property in the transaction of each access event.
builder.Services.AddAccessProjectionHandler<VisiblePropertyRebuildHandler>();

// The use cases (Gaeco.UseCase.Projection), kept the same way; list_use_cases reads their names.
builder.Services.AddUseCaseProjection<McpDbContext>(o =>
{
    o.ConsumerGroup = kafkaLogin.Group("usecase");
    o.BootstrapServers = kafka?.Address;
    o.ConfigureKafka = kafkaLogin.Apply;
});

// The state topics of the use cases assigned to this service's client (Gaeco.Graph.Projection);
// the broker shows the client only those. GraphUnionHandler derives the graph the tools query from
// them, in the transaction of each batch; GraphUnionVisibility takes a hidden use case out of it and
// puts one visible again back in.
builder.Services.AddGraphProjection<McpDbContext>(o =>
{
    o.ConsumerGroup = kafkaLogin.Group("graph");
    o.BootstrapServers = kafka?.Address;
    o.ConfigureKafka = kafkaLogin.Apply;
});
builder.Services.AddScoped<GraphUnion>();
builder.Services.AddGraphProjectionHandler<GraphUnionHandler>();
builder.Services.AddSingleton<GraphUnionVisibility>();
builder.Services.AddHostedService<GraphUnionVisibilityWorker>();

builder.Services.AddHostedService<SessionSweeper>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<ViewRefreshScheduler>());

#endregion

#region Telemetry

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(mcpOptions.ServerName + "-mcp"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());

#endregion

builder.Services.AddHealthChecks();

// The REST side of the service, next to MCP: today only the protected resource metadata.
builder.Services.AddFastEndpoints();

var app = builder.Build();

// Behind Traefik the scheme and host of the request are not the ones the client used, and the
// metadata document has to name the address the client can actually reach.
var forwarded = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto
};
forwarded.KnownIPNetworks.Clear();
forwarded.KnownProxies.Clear();
app.UseForwardedHeaders(forwarded);

if (!development.BypassAuthentication)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

// RFC 9728: where to authenticate for this resource, unauthenticated by necessity
// (Endpoints/ProtectedResourceMetadataEndpoint).
app.UseFastEndpoints();

app.MapHealthChecks("/health").AllowAnonymous();

var mcp = app.MapMcp(McpRoutes.McpPath);

if (!development.BypassAuthentication)
{
    mcp.RequireAuthorization();
}
else
{
    app.Logger.LogWarning(
        "Development:BypassAuthentication is on. /mcp accepts every request as '{Subject}' with " +
        "groups [{Groups}]. Access rights still apply to those groups - only Keycloak is missing.",
        development.Subject, string.Join(", ", development.UserGroupIds));
}

using (var scope = app.Services.CreateScope())
{
    var bootstrapper = scope.ServiceProvider.GetRequiredService<IDatabaseBootstrapper>();
    await bootstrapper.RunAsync();

    // Before the consumers start: a database without an identity is cleared with the graph store.
    await app.Services.GetRequiredService<IProjectionIdentityProvider>().EnsureAsync();

    // The graph store needs its vertex type before the first node is written, and which consumer
    // gets there first is not something this service decides - the four streams are independent.
    // Leaving it to the ontology consumer meant that on a fresh database every node upsert failed
    // with "Type with name 'Node' was not found" until an ontology happened to arrive.
    //
    // The edge types come from the catalogue rather than from a fresh ontology event, so a restart
    // restores what is already known instead of waiting for the ontology to be uploaded again.
    var graphStore = scope.ServiceProvider.GetRequiredService<IGraphStore>();
    var context = scope.ServiceProvider.GetRequiredService<McpDbContext>();

    var edgeTypes = await context.OntologyRelations
        .AsNoTracking()
        .Select(r => r.EdgeType)
        .Distinct()
        .ToListAsync();

    await graphStore.EnsureSchemaAsync(edgeTypes);

    // Regenerated on every start: the generator changes with this codebase, and a regeneration the
    // ViewRefreshScheduler had pending when the process stopped is caught up here.
    await scope.ServiceProvider.GetRequiredService<IViewGenerator>().RegenerateAsync();
}

await app.RunAsync();

/// <summary>Entry point. Public so the test host can reference it.</summary>
public partial class Program;
