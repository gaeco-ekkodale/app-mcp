# Architecture

The service reads. There is no tool here that writes, and the database login the tools run under
holds no privilege to write even if there were.

## What it does

It reads six kinds of topics (`ekkodale.gaeco.…`) and keeps a projection of them:

| Topic | What it contributes |
| --- | --- |
| `graph.public.{useCaseId}.current` (one per use case assigned to the service) | the graph: nodes, their values, the relations between them (`Gaeco.Graph.Contracts`, kept by `Gaeco.Graph.Projection`) |
| `core-use-case.public.usecases` | the use cases by id, name and description: names rather than GUIDs for `list_use_cases` (`Gaeco.UseCase.Contracts`, kept by `Gaeco.UseCase.Projection`) |
| `core-guideline.public.guidelines` | the vocabulary: every classification of every guideline, one event each (`Gaeco.Guideline.Contracts`) |
| `core-ontology.public.ontologies` | which relations may be traversed, and between what: every ontology, one event each (`Gaeco.Ontology.Contracts`) |
| `core-access.public.classificationrights` | who may see which property of which classification: one event per use case, user group and classification (`Gaeco.Access.Contracts`, kept by `Gaeco.Access.Projection`) |
| `core-access.public.usergroups` | the Keycloak user groups by id, name and path, which the `groups` claim of a token resolves against (`Gaeco.Access.Contracts`, kept by `Gaeco.Access.Projection`) |

From that it offers four tools over MCP:

| Tool | What it is for |
| --- | --- |
| `list_use_cases` | the use cases the caller may work in: assigned to the service and covered by the caller's rights. The choice is the lens for the conversation. |
| `describe_schema` | the views, columns, types and relations the caller may use — and nothing else |
| `query_properties` | one read-only SELECT against those views. The aggregation tool. |
| `query_graph` | one read-only Cypher traversal over the topology. For depths not known in advance. |

There is deliberately no `search_nodes` and no `get_node`. Either would be a query with the query
taken away.

## The three layers

The same rule is applied three times, and each layer covers something the others cannot.

**1. The schema is reduced before the model sees it.** `describe_schema` returns only what the
caller may read. A property they may not read is not described as forbidden — it is absent, so the
model never learns it exists and never writes a query that was going to fail.

**2. Row level security decides what the database returns.** Every tool call opens a transaction
as `mcp_reader` — a role that owns nothing and holds no grant beyond SELECT, which is what makes
this service read-only — and runs under the caller's lens: their groups and the chosen use case.
The service writes the lens as the owner into `reader_lens`, keyed by the backend pid of the reader
connection, before every call; the policies read it through `current_use_case()` and
`current_groups()` (`SECURITY DEFINER`). `mcp_reader` has no grant on the table, so the statement
the model wrote cannot change the lens it runs under. A session variable could not do this:
`set_config` is open to every role.
The policies on `node`, `node_property` and `edge` resolve against `visible_property`. This is the
layer that catches what a filter on the result cannot: a `count(*)` has no columns to inspect, and
a `WHERE` on a forbidden property leaks through *which* rows come back rather than through what is
in them.

| Table | Visible to the caller when |
| --- | --- |
| `node` | `visible_classification` has its classification for the use case and one of the caller's groups |
| `node_property` | `visible_property` has its classification and property for the use case and one of the groups |
| `edge` | both end classifications are in `visible_classification` |

Each policy decides on the row alone and reads no table that has a policy of its own, so a check is
one index probe, or over many rows one hash of the caller's rights per query. That needs the
classification on the row: `node_property` and `edge` carry a copy of their nodes' classification,
and composite foreign keys onto `node (id, classification_identifier)` make it impossible for the
copy to differ. `visible_classification` is `visible_property` reduced to its classifications,
written by triggers on `visible_property` only. The policies compare identifiers in collation `C`,
which is the same equality and a fraction of the cost on long URIs.

A predicate that is not leakproof, such as `ILIKE`, runs after the policy and cannot use the trigram
indexes; a search over all properties reads every row it may match. JIT is off for `mcp_reader`: the
planner costs every policy as a probe per row, which pushed ordinary queries over the JIT thresholds.

This layer is load-bearing rather than defence in depth. The service reads every state topic and
merges them into one graph, so what it stores is wider than any single use case — see below.

**3. The result is checked on the way out.** A cross-check, and the number it reports should always
be zero. It is surfaced rather than swallowed because a value other than zero is a defect in layer
two, and the only way anyone finds out is if it is visible.

## Use cases are a lens, not a partition

A use case does not own data. The same building is the same building through whichever one you look
at it; use case A carries the properties A may see and use case B the rest, and the union of them is
the node. So:

- the projection has no `use_case_id` column, on the node or anywhere else - and neither has the
  vocabulary: the guidelines are platform-wide, and which of their classifications a use case
  speaks of is decided by its access rights alone
- the graph projection reads the state topic of every use case assigned to the service, and
  `GraphUnion` merges them into one node (see [The graph projection](03-data-model.md#the-graph-projection))
- the lens is a row in `reader_lens`, written per call from the session and the token, never from
  the query text

Which is exactly why layer two matters: the store is wider than any caller.

## Which store traverses

Both are open, and the choice is per query rather than per architecture.

- **Known path, selective ends → `query_properties`.** The planner may start at whichever end is
  smaller and meet in the middle. A traversal runs in the direction it is written and cannot.
- **Unknown depth, unknown intermediate types → `query_graph`.** A recursive CTE re-enters an index
  at every level; a native traversal follows adjacency, and the gap widens with depth.
- **Branching factor alone decides nothing.** A traversal touching 10⁵ nodes touches 10⁵ nodes in
  either store.

`describe_schema` hands the model this rule of thumb along with the schema.

## Layout

```
Gaeco.Mcp.sln       solution; Directory.Build.props names the projects Gaeco.Mcp.<Folder>
Server/
  Api/              MCP endpoint, tools, auth, the Kafka readers and login, ingest services
  Domain/           models, repository interfaces, query and schema rules, no infrastructure
  Infrastructure/   McpDbContext, migrations, repositories, the reader session, the graph union
  Api.Tests/
  Infrastructure.Tests/
_docker/            compose, env schema, manifest: the AppOrchestrator package; demo check
_pipeline/          pr, integration, release and deploy on the shared templates of tools-pipelines
build/              NUKE build on Gaeco.Pipelines.Build
```
