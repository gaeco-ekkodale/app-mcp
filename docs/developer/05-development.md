# Development

## Running locally without Keycloak

```powershell
docker compose -f _docker/docker-compose-dev.yml up -d   # Postgres 18 :55432, ArcadeDB :52480
dotnet run --project Server/Api                         # http://localhost:8080
```

The launch profile `Api` turns on **`Development:BypassAuthentication`**: every request is accepted as
`Development:Subject` with the groups `Development:UserGroupIds`. It skips authentication, not
authorisation: those groups still go into the lens, the policies still apply, and a group with no
rights sees nothing. The service refuses to start with it outside `ASPNETCORE_ENVIRONMENT=Development`
and in a container. The profile `Api (with Keycloak)` runs with token validation.

The readers log in to Kafka at `localhost:9092` as `app-mcp` with the dev secret in
`appsettings.Development.json`; the client exists once a container labelled `app.client: app-mcp`
has been started in the local platform. Without Kafka they log that they cannot reach the broker and
retry; the tools then answer from an empty projection.

Point an MCP client at `http://localhost:8080/mcp`, or call a tool by hand:

```powershell
$h = @{ "Content-Type" = "application/json"; "Accept" = "application/json, text/event-stream" }
$body = '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"list_use_cases","arguments":{}}}'
Invoke-RestMethod -Method Post -Uri http://localhost:8080/mcp -Headers $h -Body $body
```

## Running it in the platform

`start.bat` (see the [README](../../README.md#develop-locally)) or by hand:

```powershell
cd _docker
docker compose -f docker-compose.yml -f docker-compose.override.yml up
```

This needs the rest of the platform: Kafka, Keycloak and the networks `gaeco-local` and
`traefik-proxy`. The override builds from source, publishes the server on `127.0.0.1:5029` and sets
`Mcp:PublicUrl` to `http://localhost:5029`. Clients find Keycloak through
`/.well-known/oauth-protected-resource`; how they log in is in [keycloak.md](07-keycloak.md).

## Tests

The unit tests need nothing. The integration tests skip themselves unless pointed at a database;
the dev containers above will do:

```powershell
$env:MCP_TEST_POSTGRES = "Host=localhost;Port=55432;Database=mcp;Username=mcp;Password=mcp"
$env:MCP_TEST_ARCADEDB = "Host=localhost;Port=52480;Database=McpServiceGraph;User=root;Password=mcpdev12345"
dotnet test Gaeco.Mcp.sln
```

`MCP_TEST_POSTGRES` points at a database the tests **drop and recreate**. Do not point it at
anything you care about.

## Migrations

The schema lives in `Server/Infrastructure/Migrations/`, including the parts Entity Framework has no
modelling for (the trigram indexes, the session functions, the `mcp_reader` role and the row level
security policies) as raw SQL inside the same migrations. Not in them: the reader password (set at
startup by `DatabaseBootstrapper`) and the classification and relation views (generated at runtime).

Add one (`McpDbContextFactory` supplies a design-time context, no connection needed):

```powershell
dotnet tool install --global dotnet-ef   # once
dotnet ef migrations add MeaningfulName `
  --project Server/Infrastructure/Infrastructure.csproj `
  --startup-project Server/Infrastructure/Infrastructure.csproj `
  --context McpDbContext `
  --output-dir Migrations
```

The service migrates itself on start. To apply by hand, set `MCP_MIGRATION_CONNECTION` to the
**owner** login and run `dotnet ef database update` with the same `--project`, `--startup-project`
and `--context`; `mcp_reader` cannot create roles, grants or policies.

A migration that touches the policies follows three rules:

1. **No `FORCE ROW LEVEL SECURITY`.** The ingest connects as the owner and has to write past the
   policies.
2. **A new table holding values needs a policy.** Without one, `mcp_reader` either cannot read it at
   all or reads all of it, and neither fails a test.
3. **A policy decides on its own row.** It reads no table with a policy of its own, compares
   identifiers in `COLLATE "C"` against the `C`-collated lookup indexes and evaluates the session
   functions once, as `(SELECT current_use_case())`. What it needs from another table is copied onto
   the row behind a foreign key, as `node_property` and `edge` do with the classification.
