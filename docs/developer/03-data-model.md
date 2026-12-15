# Data model

PostgreSQL holds the projections, the generated views and every rights decision; ArcadeDB holds
identity and classification for traversals.

## Talking to ArcadeDB

Over its HTTP API (`POST /api/v1/query/{db}`, `/command/{db}`) with `language: cypher`. That route
binds parameters, lists included, which is how a handle of fifty thousand identifiers reaches a
traversal without being written into the query text. `IGraphStore` is the one interface, with one
implementation (`ArcadeGraphStore`) and integration tests against a real ArcadeDB.

Traversals go to `/query`, which ArcadeDB answers only for statements that do not write: `CREATE`,
`MERGE`, `SET`, `DELETE` and unknown procedures are refused there, so the model's text cannot change
the graph although the login could. They pass a `limit`, because ArcadeDB otherwise stops at 20,000
rows and only says so in a `truncated` flag. The ingest writes through `/command`.

The graph holds every assigned use case and has no rights of its own, so `CypherScope` restricts
every traversal before it is sent: each `MATCH` gets the condition that every node of its patterns
has a classification the caller may see in the use case (`visible_classification`, bound as
`$gaeco_visible`). A pattern of fixed length gets a condition per node, which ArcadeDB applies while
it expands; a pattern with a variable length is named as a path and checked with
`all(… IN nodes(p) …)`. Measured on 60k nodes, both cost about what the unrestricted traversal costs.
What the rewrite cannot see is refused instead: patterns outside `MATCH` (in `WHERE`, `EXISTS`,
`COUNT {}`, pattern comprehensions), `CALL`, quantified and shortest paths, and every function
outside a fixed list (ArcadeDB's `apoc.node.degree` would count invisible neighbours). The ids a
traversal returns still go through the node policy in Postgres.

Two shapes decide whether ArcadeDB's Cypher uses the unique index on `Id`:

- **Every node is labelled `:Node`.** Without the label the planner has no index to look at and
  scans the graph.
- **A handle is unwound, not tested with `IN`.** `UNWIND $A AS x MATCH (a:Node {Id: x})` is one index
  lookup per id. `WHERE a.Id IN $A` checks each candidate against the whole list, which grows with
  the square of the handle: 2.8 s against 82 s for 50,000 ids.

The tool description gives the model both.

## Database

Postgres holds everything with a value on it and every rights decision. ArcadeDB holds identity and
classification only — enough to traverse, not enough to leak.

The schema is Entity Framework migrations, including the parts EF has no modelling for (the trigram
indexes, the session functions, the role and the policies), which are carried as raw SQL inside the
same migrations. Everything describing the shape of the database is in one ordered history. See [development.md](05-development.md#migrations).

The classification and relation views are *not* in the migrations: they are generated at runtime
from whatever the current guidelines and ontologies say, and regenerated whenever either changes.
Guideline events only mark the views stale; they are regenerated after five seconds without events,
after a minute at the latest during a long upload (`ViewRefreshScheduler`), and on every start.

**PostgreSQL 15 or newer is required.** `security_invoker` is what makes the policies apply
underneath the generated views, and it does not exist before 15. The service refuses to start on an
older server rather than answering every question, some of them with data the caller may not see.

## The graph projection

The event router publishes the graph as each use case may see it on
`ekkodale.gaeco.graph.public.<useCaseId>.current` (contract: the `Gaeco.Graph.Contracts` package, rules in
[core-event-router, docs/developer/06-contract.md](https://github.com/gaeco-ekkodale/core-event-router/blob/main/docs/developer/06-contract.md)). The `Gaeco.Graph.Projection` package reads the topics
of the use cases assigned to the service into its database.

## Assigned use cases

The admin assigns use cases to the service in PlatformConfig; that assignment is the Kafka ACL of
the client `app-mcp`, which may read the state topics of these use cases only. The graph projection
subscribes to the topic pattern and so reads exactly these, a use case assigned later as well. There
is no use case id in the configuration.

A use case whose topic the client no longer sees (assignment withdrawn, ACL error, topic gone) is
hidden: it leaves `IGraphProjectionProgress.Current.UseCases`, and its rows stay in `graph_node` and
`graph_relation`. When it is visible again, the projection reads on. Its rows are deleted only when
the use case is deleted.

`IAssignedUseCases` takes them from `IGraphProjectionProgress.Current.UseCases`, complete once
`Listed`. The tools use them on top of the access rights:

- `list_use_cases` lists and accepts only use cases that are assigned and covered by the caller's
  rights. Another one is refused with a message that says why (not assigned, or still being read
  after a start).
- `describe_schema`, `query_properties` and `query_graph` check on every call that the chosen use case
  is still assigned, and answer with an error otherwise. A hidden use case is not assigned.
- The graph union (`node`, `node_property`, `edge`, ArcadeDB) holds the assigned use cases only; see
  below.

| Table | Content |
| --- | --- |
| `graph_node` | per use case and node: classification, status, version, the values the use case may read (`jsonb`) |
| `graph_relation` | per use case: subject, predicate, object |
| `graph_batch`, `graph_checkpoint` | the applied batches, the read position per topic |

Only the package writes them. In the transaction of each batch, `GraphUnionHandler` has
`GraphUnion` derive what the tools query from the rows of the assigned use cases:

- **`node`, `node_property`.** A node is the union over the assigned use cases that hold it
  `Active`: their values together, an explicitly empty value as no value. A node no assigned use case
  holds active (archived, withdrawn, hidden, or no longer readable) leaves `node` and the graph store;
  its properties and edges go with it by foreign key. A property row carries the node's
  classification.
- **`edge`.** A relation is an edge while an assigned use case holds it and both of its ends are in
  `node`. A relation that arrives before its ends waits in `graph_relation` and is drawn when the end
  appears. An edge carries the classifications of both ends.
- **Graph store.** New nodes and drawn or removed edges are mirrored into ArcadeDB in scripts of 200
  statements, under the edge type the ontology catalogue gives the predicate; a predicate without one
  stays in Postgres only.
- **Hidden or visible again.** The projection calls no handler then. `GraphUnionVisibilityWorker`
  runs `GraphUnionVisibility` on every change of the progress; it reads the database only when the
  set of assigned use cases differs from `union_use_case`, the use cases the union was last brought in
  line with. It then computes each node and relation of a use case that was hidden or is visible
  again anew, 1000 per transaction, under the same advisory lock as the handler. Until the assigned
  use cases are listed after a start, the handler counts the use cases in `union_use_case` as well.

Node ids are GUIDs here; a node or relation end with another id is skipped and logged. `as_of` in
every answer is when the graph projection last saved its read position.

## The guideline projection

The GuidelineService publishes each guideline on `ekkodale.gaeco.core-guideline.public.guidelines` as
small self-contained events, one per classification (contract: the `Gaeco.Guideline.Contracts` package). The
`Gaeco.Guideline.Projection` package consumes the topic into the `gaeco_guideline_*` tables, with its
read position in `gaeco_guideline_checkpoint` (group `app-mcp.guidelines`). `GuidelineIngestService`
is its handler: it derives the catalogue from what each batch changed, in the batch's transaction.

| Change | What happens |
| --- | --- |
| guideline header upserted | nothing - the name and domain of a guideline are not part of the vocabulary |
| classification upserted | the rows of that guideline for that classification (`guideline_classification`, `guideline_entry`) are replaced as a whole; the catalogue entry of the classification is re-merged |
| classification deleted, or only referenced (`ReferencedOnly`) | the rows of that guideline for that classification are deleted; the catalogue entry goes only if no other guideline defines the classification |
| guideline header deleted | the same, for every classification of the guideline |

`classification` and `classification_property` are the merge of every guideline defining a
classification, because the graph and the views know a classification by its identifier alone.
Where two guidelines disagree, the one with the lowest id speaks. View names are minted over the
whole catalogue in identifier order, so they depend on which classifications exist and not on the
order the events arrived in; column names are minted per classification.

After each batch the resolved rights (`visible_property`) are rebuilt for the use cases whose access
rights (`gaeco_access_classification_rights`, see below) name one of the touched classifications,
and only for those classifications. An access right names a use case and a classification, never a
guideline: it resolves against every guideline that defines the classification. Access rights and
nodes of a deleted classification are not deleted here: both are copies of what the AccessService
and the event router publish, and until they withdraw them, a right on a classification no guideline defines resolves to nothing.

## The ontology projection

The OntologyService publishes each ontology on `ekkodale.gaeco.core-ontology.public.ontologies` as one
self-contained event (contract: the `Gaeco.Ontology.Contracts` package), keyed by the ontology id. The
`Gaeco.Ontology.Projection` package consumes the topic into the `gaeco_ontology_*` tables, with its
read position in `gaeco_ontology_checkpoint` (group `app-mcp.ontology`). `OntologyIngestService` is
its handler, in the batch's transaction:

| Change | What happens |
| --- | --- |
| ontology upserted | the rows of that ontology in `ontology_relation` are replaced as a whole from the projection; the edge types are made known to ArcadeDB, and the edges of properties new to the catalogue are added to it |
| ontology deleted | the rows of that ontology are deleted |

A property gives one row per subject and object class the projection holds for it (`domain_uri`,
`range_uri`). The label comes from the predicate, if there is one. The other ontologies keep their
rows. View names and edge types are minted over the whole catalogue in property URI order.

Both handlers mark the generated views stale; `ViewRefreshScheduler` regenerates them once the
changes have settled, and again when a reader reaches the end of its topic, after its last batch
is committed.

## The access projection

The AccessService publishes the rights on `ekkodale.gaeco.core-access.public.classificationrights`, one
self-contained event per use case, user group and classification, and the user groups on
`ekkodale.gaeco.core-access.public.usergroups`, one event per group (contract: the `Gaeco.Access.Contracts`
package). The `Gaeco.Access.Projection` package consumes both topics and keeps them in this
service's database:

| Table | Content |
| --- | --- |
| `gaeco_access_classification_rights` | one row per use case, user group and classification, with the right (`Read` or `Write`) per property identifier as one `jsonb` object |
| `gaeco_access_user_group` | one row per Keycloak user group: id, name and full path (`/Planners`) |
| `gaeco_access_checkpoint` | the read position of the reader (group `app-mcp.access`), per topic |
| `gaeco_access_*_rebuild` | the state before a running rebuild |

Each applied batch, its effect on these tables, the rebuild of `visible_property` and the checkpoint
are one transaction: `VisiblePropertyRebuildHandler` rebuilds the resolved rights of the touched
classifications inside it, under the same per-use-case lock the guideline rebuild takes. A withdrawn
right therefore stops working the moment its batch is applied. The topics are fixed by the contract,
the consumer group in `Program.cs`; the broker address is `Kafka:Address`, the login the one of all
readers (see [Kafka](02-interfaces.md#kafka)).

The rights are keyed by group id, a token names groups by path. On every tool call
`UserGroupProvider` resolves the `groups` claim through `IAccessCatalog.ResolveUserGroupIdsAsync`:
a claim starting with `/` matches the full path of a group at any depth, any other claim the name of
a top-level group, compared ordinally. A group the projection does not know (yet) is left out and
logged; a failing lookup throws instead of answering with no groups.

A right is resolved by classification identifier and property identifier against every guideline
that defines the classification. `Write` includes `Read`; per group and property the stronger right
is kept, stored as `PropertyRight` (`Write` = 1, `Read` = 2). A property without a right has no row.
The rights of every group stay on the producer side: `mcp_reader` has no grant on the
`gaeco_access_*` tables and learns its own rights through `visible_property` only.

The read position lives in `gaeco_access_checkpoint`. A new projection identity empties these
tables together with the rest of the projection, and the empty checkpoint replays both topics from
the beginning.

## The use case projection

The UseCaseService publishes each use case on `ekkodale.gaeco.core-use-case.public.usecases` as one
self-contained event (contract: the `Gaeco.UseCase.Contracts` package). The `Gaeco.UseCase.Projection`
package consumes the topic and keeps it in this service's database:

| Table | Content |
| --- | --- |
| `gaeco_usecase_use_case` | one row per use case: id, name, description |
| `gaeco_usecase_checkpoint` | the read position of the reader (group `app-mcp.usecase`) |

| Event | What happens |
| --- | --- |
| `UseCaseUpserted` | the use case is inserted or replaced |
| `UseCaseDeleted` | the use case is deleted |

The projection decides nothing: `list_use_cases` lists the assigned use cases the caller has rights
in (`visible_property`) and takes their names from `gaeco_usecase_use_case`. A use case the projection
does not hold (yet) is listed without a name; a name without rights lists nothing. `mcp_reader` has
no grant on the `gaeco_usecase_*` tables, because they name every use case on the platform; the
tool reads them as the owner. As with the access projection, the read position lives in the
checkpoint, so a new projection identity empties both tables and the topic is replayed.

## Two database logins

One database, two logins, and they must not be confused.

| Login | Used by | What it may do |
| --- | --- | --- |
| `McpService` (owner) | the migrations and the Kafka consumers | everything. It owns the tables, so the policies do not apply to it — which is what lets the ingest fill a projection that is wider than any single caller. |
| `mcp_reader` | every tool call | `SELECT` on the projection, the catalogue and the generated views. Nothing else. It owns nothing, so the policies do apply. |

That split is the whole rights model. Point the tools at the owner and everything still works — and
nothing is enforced any more, silently. There is no third login: a separate ingest account would
still have to bypass the policies to do its job, so it would buy a name and no property.

`mcp_reader` is a constant in the code, not a setting, because the policies name it in a migration;
a configurable name is a way to end up with policies that match nobody. Only its password is
configuration, and it is set at startup rather than in a migration.

ArcadeDB has one login. It holds no values — identity and classification only — so there is nothing
there to grant separately.
