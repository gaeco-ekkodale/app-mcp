# How a question becomes an answer

Three walkthroughs. The architecture is in [Architecture](01-architecture.md); this is what actually
happens on the wire.

## Starting a session

An MCP client that has never seen this server has to find out where to authenticate. That is what
the protected resource metadata is for, and it is why an external client such as Claude can be
pointed at the URL and nothing else.

```mermaid
sequenceDiagram
    actor U as Person
    participant C as MCP client
    participant M as MCP service
    participant K as Keycloak

    C->>M: POST /mcp (no token)
    M-->>C: 401 + WWW-Authenticate → /.well-known/oauth-protected-resource/mcp
    C->>M: GET the resource metadata
    M-->>C: authorization server = Keycloak, scope mcp
    C->>K: authorization code + PKCE, client_id = metadata URL (CIMD), scope mcp
    Note over K: fetches the metadata document behind client_id
    K-->>U: login screen
    U-->>K: credentials
    K-->>C: access token (aud app-mcp, groups claim)
    C->>M: initialize + tools/list
    M-->>C: four tools
```

Every later request carries `Mcp-Session-Id`. That header is what the pinned reader connection and
the chosen use case hang off, so two conversations by the same person do not share handles. A
client without it falls back to one session per user.

## "How many buildings are in Wiesbaden?"

One hop, and no handles needed — the answer is a single number.

```mermaid
sequenceDiagram
    participant C as MCP client
    participant M as MCP service
    participant P as Postgres

    C->>M: list_use_cases
    M->>P: SELECT DISTINCT use_case_id FROM visible_property WHERE user_group_id = ANY(…)
    M->>P: names FROM gaeco_usecase_use_case
    P-->>M: use cases with rights
    Note over M: keeps the ones assigned to the service (graph projection progress)
    M-->>C: chosen implicitly

    C->>M: describe_schema
    M->>P: visible_property ⋈ classification ⋈ classification_property ⋈ ontology_relation
    P-->>M: v_building, v_address, r_has_address
    M-->>C: views, columns, types, relations, as_of

    Note over C: the city hangs off the address,<br/>not off the building → one hop

    C->>M: query_properties(SQL)
    M->>P: as owner: reader_lens (pid of the reader connection) = use case, groups
    M->>P: SET LOCAL statement_timeout
    M->>P: SELECT count(DISTINCT b.id) …
    P-->>M: 7
    M-->>C: { rowCount: 1, rows: [[7]], asOf: … }
```

The statement the model writes:

```sql
SELECT count(DISTINCT b.id) AS anzahl
  FROM v_building b
  JOIN r_has_address ha ON ha.building_id = b.id
  JOIN v_address a      ON a.id = ha.address_id
 WHERE a.city ILIKE '%Wiesbaden%';
```

This is the case the result filter alone could never handle. What comes back is one number with no
classification and no property on it. Whether it is right was decided earlier: if the caller may not
read `Address.city`, the column is NULL, the predicate matches nothing, and the answer is 0.

## "Which buildings in Wiesbaden have a door from manufacturer X?"

The ontology path is
`Address → Building → IfcProject → IfcBuilding → IfcStorey → IfcDoor`.

Known length, selective at both ends — so it belongs in one SQL statement, where the planner may
start at whichever end is smaller:

```sql
SELECT DISTINCT b.id, b.name
  FROM v_address a
  JOIN r_has_address       ha ON ha.address_id  = a.id
  JOIN v_building          b  ON b.id  = ha.building_id
  JOIN r_has_project       hp ON hp.building_id = b.id
  JOIN v_ifc_project       pr ON pr.id = hp.project_id
  JOIN r_contains_building cb ON cb.project_id  = pr.id
  JOIN v_ifc_building      ib ON ib.id = cb.building_id
  JOIN r_contains_storey   cs ON cs.building_id = ib.id
  JOIN v_ifc_storey        st ON st.id = cs.storey_id
  JOIN r_contains_door     cd ON cd.storey_id   = st.id
  JOIN v_ifc_door          d  ON d.id  = cd.door_id
 WHERE a.city ILIKE '%Wiesbaden%'
   AND d.manufacturer = 'X'
 LIMIT 200;
```

The relation views take two things off the model's hands: the URI literal, and which end of the edge
a node hangs off. `ha.address_id = a.id` reads correctly by itself even though `hasAddress` is
modelled from the building towards the address — and the index on `edge (object_id, property_uri)`
is what carries that direction.

### Where handles come in

Take the depth away and the same question needs three steps:

```
query_properties("SELECT id FROM v_address WHERE city ILIKE '%Wiesbaden%'", into: "A")
query_graph("UNWIND $A AS x MATCH (a:Node {Id: x})-[*1..8]->(d:Node)
             WHERE d.ClassificationIdentifier = '…/IfcDoor'
             RETURN DISTINCT d.Id", inputs: ["A"], into: "B")
query_properties("SELECT id, name FROM v_ifc_door WHERE id IN $B AND manufacturer = 'X'")
```

Step two might find fifty thousand doors. Without handles those identifiers would have to be written
out as text, sent to the model, and sent back — the model reduced to an expensive, lossy pipe
between two databases. With handles the server keeps the rows and the model carries `$B`.

```mermaid
sequenceDiagram
    participant C as MCP client
    participant M as MCP service
    participant P as Postgres (pinned connection)
    participant A as ArcadeDB

    C->>M: query_properties(… into "A")
    M->>P: CREATE TEMP TABLE h_a ON COMMIT PRESERVE ROWS AS SELECT …
    P-->>M: 48 rows
    M-->>C: { handle: "A", rowCount: 48, rows: [preview] }

    C->>M: query_graph(… inputs ["A"], into "B")
    M->>P: SELECT * FROM h_a
    P-->>M: 48 ids
    M->>P: visible classifications of the caller in the use case
    M->>A: cypher restricted to them, with $A bound server-side
    A-->>M: 50000 ids
    M->>P: CREATE TEMP TABLE h_b AS SELECT unnest(…)
    M-->>C: { handle: "B", rowCount: 50000, rows: [preview] }

    C->>M: query_properties("… WHERE id IN $B …")
    M->>P: SELECT … FROM v_ifc_door WHERE id IN (SELECT * FROM h_b) …
    P-->>M: 2 rows
    M-->>C: { rows: [...], asOf: … }
```

Each handle was filled by a query that had already been through the policies, so a later step cannot
reach anything an earlier one could not. That property is what makes it safe to hand identifiers
around at all, and it is covered by a test against a real database
(`A_handle_carries_only_visible_rows`).
