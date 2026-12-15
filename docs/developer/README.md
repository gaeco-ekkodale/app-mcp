# MCP Service: developer documentation

The MCP Service is an MCP server that lets an LLM client answer questions about gaeco building data. It
reads the graph of its assigned use cases, the guidelines, ontologies, access rights and user groups
from Kafka into PostgreSQL and ArcadeDB, and offers four read-only tools under row level security.

- [Architecture](01-architecture.md): what it does, the three layers of rights, use cases as a lens, which store traverses, layout
- [Interfaces](02-interfaces.md): the MCP tools, handles, Kafka, sessions
- [Data model](03-data-model.md): ArcadeDB, the database, the projections, assigned use cases, the two database logins
- [Configuration](04-configuration.md): settings, compose variables, labels
- [Development](05-development.md): running locally, in the platform, tests, migrations
- [Request flow](06-request-flow.md): three walkthroughs of what happens on the wire
- [Keycloak](07-keycloak.md): the audience scope `mcp` and how MCP clients log in
