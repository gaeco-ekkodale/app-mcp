# Configuration

ASP.NET Core configuration: `Server/Api/appsettings.json`, `appsettings.Development.json`, and
environment variables with `__` as separator. The package sets them in `_docker/docker-compose.yml`
from the variables of `_docker/.env.schema.yaml`.

| Setting | Compose source | What |
| --- | --- | --- |
| `Postgres:Host`, `Port`, `Database`, `User`, `Password` | `MCP_POSTGRES_PASSWORD` | the owner login `McpService`: migrations and ingest |
| `Postgres:ReaderPassword` | `MCP_POSTGRES_READER_PASSWORD` | the password of `mcp_reader`, set at startup; every tool call runs as this role |
| `ArcadeDb:Host`, `Port`, `UseSsl`, `Database`, `User`, `Password`, `CommandTimeoutSeconds` | `MCP_ARCADEDB_PASSWORD` | the graph store, HTTP API on 2480 |
| `KEYCLOAK_CLIENT_ID`, `KEYCLOAK_CLIENT_SECRET` | fixed `app-mcp`, `KEYCLOAK_CLIENT_SECRET` | the Kafka login and the audience tokens must carry |
| `Kafka:Address` | `KAFKA_ADDRESS` | the broker |
| `Kafka:TokenEndpoint` | `KEYCLOAK_URL`, `KEYCLOAK_REALM` | where the Kafka login fetches its token |
| `Keycloak:ServerUrl` | `KEYCLOAK_SERVER_HOSTNAME` | how the service reaches Keycloak (signing keys) |
| `Keycloak:Authority` | `KEYCLOAK_SERVER_HOSTNAME`, `KEYCLOAK_REALM` | the issuer in the tokens and the address handed to clients |
| `Keycloak:Realm` | `KEYCLOAK_REALM` | |
| `Mcp:PublicUrl` | `DOMAIN` (`https://mcp.<DOMAIN>`) | the address clients reach; goes into the protected resource metadata and `WWW-Authenticate` |
| `Mcp:ServerName` | | the MCP server name, default `gaeco` |
| `Query:*` | | limits, `appsettings.json`: `StatementTimeoutSeconds` (5), `MaxRows` (500), `PreviewRows` (5), `MaxHandlesPerSession` (10), `MaxHandleRows` (100000), `SessionIdleMinutes` (30), `MaxSessions` (50) |
| `OpenTelemetry:OtlpEndpoint` | `OTLP_ENDPOINT` | traces |

`Keycloak:ServerUrl` and `Keycloak:Authority` are set separately on purpose: inside a container
network they are not the same address, and swapping them breaks the login in a way that looks like
Keycloak's fault. The Postgres server must be 15 or newer; the service refuses to start on an older
one. `max_connections` (200 in the compose) has to leave room for `Query:MaxSessions` reader
connections plus the ingest.

## Labels

The service is the client `app-mcp` (label `app.client: app-mcp`, with `app.client.kafka` for its Kafka
login and `app.client.secret` for the secret `KEYCLOAK_CLIENT_SECRET` the AppOrchestrator generates).
The platform creates the client when it installs the package.
