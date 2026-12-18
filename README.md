<div align="center">
  <img src="https://raw.githubusercontent.com/gaeco-ekkodale/.github/main/assets/gaeco_logo_horizontal_color.png" width="200" alt="gaeco logo">

  # app-mcp

  <em>An MCP server that lets an LLM client answer questions about gaeco building data - and only about the part of it the person asking is allowed to see.</em>

  [![License](https://img.shields.io/badge/license-fair--code-blue.svg)](LICENSE.md)
  [![Version](https://img.shields.io/github/v/release/gaeco-ekkodale/app-mcp)](../../releases)

  [gaeco-ekkodale Organization](https://github.com/gaeco-ekkodale) · [All Repos](https://github.com/orgs/gaeco-ekkodale/repositories)
</div>

---

gaeco (Graphs for Architecture, Engineering, Construction, Operations) is an event-driven microservice platform for BIM data management. It translates external building-industry standards (IFC, IBPDI, Brick Schema, ASHRAE 223 and others) into a shared, versioned classification and relationship model (Guideline + Ontology) and exposes consistent, graph-based building data (Instance) across use cases and departments — without forcing every consumer onto one rigid schema. Built for organizations managing building/portfolio data across disconnected departmental systems (construction, facilities management, leasing, accounting) that need automatic, reliable data propagation instead of manual, error-prone hand-offs.

> This project is licensed under the [Source Available](LICENSE.md). Source code is viewable and usable; commercial use is restricted.

# MCP Service

An MCP server that lets an LLM client (Claude, the MCP Inspector, any MCP client) answer questions
about gaeco building data, and only about the part the person asking may see. It reads the graph of
the use cases assigned to it, the guidelines, ontologies, access rights and user groups from Kafka
into PostgreSQL and ArcadeDB, and offers four read-only tools: `list_use_cases`, `describe_schema`,
`query_properties` (SQL) and `query_graph` (Cypher). Row level security under the caller's groups
and use case decides what every query returns. It writes nothing.

It runs as part of the gaeco platform: install the package with the AppOrchestrator, or start the
whole platform as described in the [quick start](https://github.com/gaeco-ekkodale/gaeco). The
package README for admins is [_docker/README.md](_docker/README.md).

## Develop locally

The service alone, without Keycloak and Traefik (Postgres 18 on `localhost:55432`, ArcadeDB on
`localhost:52480`):

```powershell
docker compose -f _docker/docker-compose-dev.yml up -d
dotnet run --project Server/Api        # http://localhost:8080/mcp, authentication bypassed
```

Tests (the integration tests skip themselves unless `MCP_TEST_POSTGRES` / `MCP_TEST_ARCADEDB` are
set, see [docs/developer/05-development.md](docs/developer/05-development.md#tests)):

```powershell
dotnet test Gaeco.Mcp.sln
```

Next to a running gaeco platform (network `gaeco-local`), from the repository root:

| Command | What it does |
| --- | --- |
| `start.bat 1 [channel]` | starts the service from the images without a build |
| `start.bat 2` | builds the image from local source, starts the service |
| `start.bat 3` | builds the image from local source, starts nothing |
| `start.bat nobuild` | mode 1 with the tags in `_docker/.env` |
| `start.bat demo` | checks the demo data: waits until `query_graph` finds the demo building (`_docker/demo/seed.py`) |

`start.bat demo` takes the stack's values from the `.env` of the gaeco repository and the helper
`gaeco_demo` from its `demodata/lib`: set `GAECO_EXT_DIR` to the gaeco repository (default `../gaeco`,
then `../gaeco-ext`).

The channel picks the images of mode 1: `1` latest-dev, `2` latest-test, `3` latest, `4` the tags
in `_docker/.env`. Missing arguments are asked for; the clean start deletes the Postgres and ArcadeDB
data below `VOLUME_BASE_PATH`. `start.bat` creates a missing `_docker/.env` from `.env.example`; the
server image needs `_docker/nuget.config` (from `nuget.config.example`) for the `Gaeco.*` packages.
The server listens on `http://localhost:5029/mcp`. Connect Claude Code with
`claude mcp add --transport http gaeco http://localhost:5029/mcp`
(login: [docs/developer/07-keycloak.md](docs/developer/07-keycloak.md)).

The CI build (`build/`, `_pipeline/`) is not part of the public repository.

## Documentation

- [docs/user/](docs/user/README.md): what a user notices of the service
- [docs/developer/](docs/developer/README.md): topics, tools, the three layers of rights, handles,
  ArcadeDB, the projections, the two database logins, configuration, running locally, tests, migrations
- [docs/developer/06-request-flow.md](docs/developer/06-request-flow.md): three walkthroughs of what
  happens on the wire
- [docs/developer/07-keycloak.md](docs/developer/07-keycloak.md): the audience scope `mcp` and how MCP
  clients log in
- The platform: [quick start](https://github.com/gaeco-ekkodale/gaeco),
  [user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user),
  [writing an app](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules)
