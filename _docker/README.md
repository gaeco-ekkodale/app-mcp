# MCP Service

Lets an AI assistant answer questions about your building data — in plain language, and only about
the data the person asking is allowed to see.

Someone can ask *how many buildings do we have in Wiesbaden* or *which buildings have doors from
this manufacturer*, and get an answer drawn from the same data the rest of gaeco works on.

## What it can and cannot do

It **reads**. It cannot create, change or delete anything, and it is not able to publish to any
other service. That is not a setting that can be switched: the database account it uses has no
permission to write.

What each person sees is decided by the same access rights that govern the rest of the platform.
Someone who may not see a property will not see it here either — not in an answer, not in a total,
and not in a list of what is available to ask about. If the rights change, the change takes effect
immediately.

## What you need before installing

- **Keycloak**. Users log in through it as usual. The platform creates the service's own client,
  `app-mcp`, when it installs the package; the service uses it to read from Kafka. The service only
  accepts tokens issued for `app-mcp`, which the client scope `mcp` of the gaeco realm takes care of;
  a realm imported before that scope existed needs it added by hand (see
  [docs/developer/07-keycloak.md](https://github.com/gaeco-ekkodale/app-mcp/blob/main/docs/developer/07-keycloak.md)).
- **Kafka**, carrying the gaeco data streams, guidelines and ontologies included.

The service brings its own two databases and sets them up on first start.

**PostgreSQL 15 or newer.** The bundled database is 18. If you point this at an existing
PostgreSQL 14 server it will refuse to start, on purpose — on 14 it could not enforce access rights
correctly, and failing to start is better than answering with data someone should not see.

## After installing

The service is reachable at the hostname you configured, under `/mcp`. Give that address to the AI
client — Claude, for example — and it will ask the person to log in through Keycloak the first time.

A first start reads the full history of the data streams, so it can take a while before answers are
complete. Every answer carries the time it is current as of, so an assistant can say how fresh it is.

## Settings worth knowing

Most settings can stay as they are. These are the ones with a visible effect:

| Setting | What it changes |
| --- | --- |
| Domain | the service is reachable at `mcp.<Domain>`, the address people point their AI client at |
| Keycloak host, Keycloak realm | where people log in and which tokens the service accepts |

The two Postgres passwords are separate on purpose and should stay that way. One is used to fill the
data in, the other to read it out, and only the second one is subject to the access rights.
