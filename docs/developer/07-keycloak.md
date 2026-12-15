# Keycloak

To check tokens, this service needs no Keycloak client: `KEYCLOAK_SERVER_HOSTNAME` and
`KEYCLOAK_REALM` are all it is configured with. Its own client `app-mcp` (label `app.client: app-mcp`)
is its Kafka login and the audience a token needs here (section 1a); the platform creates it when
it installs the package, with the secret `KEYCLOAK_CLIENT_SECRET` the AppOrchestrator generates
(label `app.client.secret`); the compose sets `KEYCLOAK_CLIENT_ID=app-mcp`. What needs a
client is **the MCP client** — Claude, the MCP Inspector, whatever the person uses — which has to
obtain a token in the first place. None of the other gaeco backends need this, because their login
is handled by the shell; an MCP client is its own application.

## 1. The `groups` claim

Nothing has to be configured for the `groups` claim: the realm has a `groups` client scope with an
`oidc-group-membership-mapper` (`full.path: true`) in its **default** default-scopes, so every new
client gets it.

The access rights are keyed by group id, the claim carries paths (`/Planners`,
`/Portfolio/Controlling`). The service resolves them against the user groups the AccessService
publishes on `ekkodale.gaeco.core-access.public.usergroups`, which `Gaeco.Access.Projection` keeps in
`gaeco_access_user_group`: a path matches exactly, at any depth; a claim without a leading `/`
matches a top-level group by name. A group the AccessService has not published (yet) resolves to
nothing and is logged as a warning.

## 1a. The audience: client scope `mcp`

The service only accepts a token whose `aud` contains `app-mcp` (`KEYCLOAK_CLIENT_ID`) or its
resource URL `https://<mcp-host>/mcp`. Any other token of the realm is a 401 — in particular the
PluginHost's user token, which every app server receives and could otherwise pass on.

`app-mcp` gets into `aud` through the client scope `mcp`: an audience mapper with the custom
audience `app-mcp`, access token only. The realm export of the platform (`keycloak/gaeco-realm.json` in
[gaeco](https://github.com/gaeco-ekkodale/gaeco)) has it as a **default optional** scope of the realm, so every client created afterwards —
also one from a Client ID Metadata Document — can request it, and none gets it without asking. The
service names `mcp` in `scopes_supported` of its resource metadata and as `scope` in
`WWW-Authenticate`, so an MCP client following the spec requests it.

The resource URL is accepted as well: with the experimental feature `resource-indicators` Keycloak
replaces `aud` with the `resource` the client sends, and `app-mcp` disappears from it.

**In an existing realm** the import does not run again; set it up by hand:

1. **Client scopes → Create client scope** `mcp`, type *Optional*, protocol OpenID Connect,
   *Include in token scope* on.
2. In it, **Mappers → By configuration → Audience**: *Included Custom Audience* `app-mcp`,
   *Add to access token* on, *Add to ID token* off.
3. Clients that exist already do not get a new realm default: add `mcp` to each that should reach
   this service — a client created by hand (below) and the client of Open WebUI as **Default**, so
   the token carries the audience whether or not the application requests the scope; a client
   created from a metadata document before the scope existed as **Optional**.

## 2. The client the person logs in with

> **Not one per MCP tool.** The four tools sit behind one endpoint and one token; they need no
> Keycloak configuration at all. What needs a client is the *application* the person runs — Claude,
> the MCP Inspector, an editor extension.

| Application | Way in |
| --- | --- |
| Claude Code, Claude Desktop / claude.ai | Client ID Metadata Document: the MCP URL, nothing else |
| Open WebUI | forwards the user's token of its own client; that client needs `mcp` as default scope |
| the MCP Inspector, anything that takes a client id | a client you create yourself |
| something that can only register itself | dynamic client registration — last resort |

### Client ID Metadata Documents — Claude

Since MCP 2025-11-25 a client's id can be a URL: the client publishes a JSON document describing
itself, and Keycloak fetches it instead of having the client register. Nobody writes into the realm
by hand and the anonymous registration policy stays shut. Keycloak creates a client named after the
URL on first use, with the realm's default scopes — `mcp` among the optional ones — and consent
required.

The feature is experimental (`KC_FEATURES` contains `cimd` in the platform's Keycloak compose files);
check this section after every Keycloak upgrade. The realm export carries the client profile
`mcp-claude` and the client policy `mcp-cimd`; in an existing realm create them by hand:

- **Realm settings → Client Policies → Profiles → Create** `mcp-claude`, executor *Client ID Metadata
  Document*: *Allow http scheme* off, *Trusted domains* `claude.ai`, `localhost`, `127.0.0.1`,
  *Restrict same domain* off (Claude Code's id lives on `claude.ai`, its callback on `localhost`),
  *Accept Public Client with Confidential-only Grant Types* on (Claude Desktop needs it).
- **Realm settings → Client Policies → Policies → Create** `mcp-cimd`: condition `client-id-uri`,
  scheme `https`, trusted domains `claude.ai`; profile `mcp-claude`.

| Client | `client_id` | Redirect URI |
| --- | --- | --- |
| Claude Code | `https://claude.ai/oauth/claude-code-client-metadata` | `http://localhost:<port>/callback` |
| Claude Desktop / claude.ai | `https://claude.ai/oauth/mcp-oauth-client-metadata` | `https://claude.ai/api/mcp/auth_callback` |

Connect with `claude mcp add --transport http gaeco https://<mcp-host>/mcp` and `/mcp` →
*Authenticate*, or in Claude Desktop with *Settings → Connectors → Add custom connector* and the URL
only. Keycloak needs outbound HTTPS to `claude.ai` to fetch the document. Claude Desktop's connector
runs on Anthropic's side, so this service and Keycloak have to be reachable from the internet; for
the local stack use `mcp-remote` (section 2b).

With `resource-indicators` switched on as well, Claude's `resource` parameter is refused unless
`https://<mcp-host>/mcp` is in the executor's *Resource indicator allow list*.

### A client you create yourself

Create a public client:

| Setting | Value |
| --- | --- |
| Client ID | e.g. `mcp-client` |
| Client authentication | **Off** (public: the application cannot keep a secret) |
| Standard flow | **On** |
| Direct access grants | On — not for normal use, but it is what makes the smoke test below possible |
| PKCE method | **`S256`**, set explicitly: a public client without PKCE is an authorization code waiting to be intercepted. |
| Valid redirect URIs | see below |
| Client scopes | `mcp` as **Default** instead of Optional (section 1a) |

**Check first that the application lets you enter a client id.** A hand-made client is only useful
if there is a field to type it into; a client that only speaks dynamic registration has nowhere to
put it, and then this path does not work at all.

#### Finding the redirect URI

Do not guess it. Leave the field with a placeholder, start the login once, and Keycloak will refuse
with *"Invalid parameter: redirect_uri"* — the URI it refused is in the server log:

```powershell
docker logs <keycloak container> --tail 50 | Select-String redirect_uri
```

What comes back also tells you whether the hand-made client is in play at all:

| In the log | What the client did | What to do |
| --- | --- | --- |
| `error="invalid_redirect_uri"` with a URI | used the client id you gave it | register that URI |
| `error="invalid_client"` or nothing at all | tried to register itself, and was refused by the Trusted Hosts policy | the manual path is not available for this client — see dynamic registration below |

Register exactly that, and repeat the attempt once. **Whether the URI is the same both times is the
whole decision:**

- **Same URI** — a browser-based client, which serves its callback from a fixed address. One entry
  and you are done; dynamic registration buys nothing.
- **Different port each time** — a desktop application, which opens a loopback listener on whatever
  port is free (RFC 8252). A fixed entry cannot follow that.

Keycloak matches redirect URIs literally; with `http://localhost:5000/*` registered:

| Attempted redirect URI | Result |
| --- | --- |
| `http://localhost:5000/callback` | accepted |
| `http://localhost:5001/callback` | **refused** — the port is matched literally |
| `http://127.0.0.1:5000/callback` | **refused** — `127.0.0.1` is not `localhost` to Keycloak |

So for the second case there is no tidy fixed entry. The choices are a wildcard that covers every
local port, or dynamic registration — and at that point dynamic registration is the smaller of the
two, because a wildcard over all loopback ports is permanent while a registration policy can be
narrowed to a host.

#### Proving it works before involving any MCP client

The direct access grant gets a token without a browser, which tests the whole chain: token →
`groups` claim → group resolution against the projected user groups → row level security → data.

```powershell
$token = (Invoke-RestMethod -Method Post `
  -Uri http://localhost:9345/realms/gaeco/protocol/openid-connect/token `
  -Body @{ client_id = "mcp-client"; grant_type = "password"
           username  = "<user>";     password   = "<password>" }).access_token

$headers = @{ Authorization = "Bearer $token"
              "Content-Type" = "application/json"
              Accept = "application/json, text/event-stream" }

Invoke-RestMethod -Method Post -Uri http://localhost:5029/mcp -Headers $headers -Body (@{
  jsonrpc = "2.0"; id = 1; method = "tools/call"
  params = @{ name = "list_use_cases"; arguments = @{} }
} | ConvertTo-Json -Depth 5)
```

A use case in the answer means every layer is working. An empty list means the token is fine but no
use case is assigned to `app-mcp` in PlatformConfig, or the user is in no group that holds rights in
an assigned one, or in one the service does not know yet — see sections 3 and 1. The note in the
answer says which of the first two; an unknown group is logged as a warning.

Turn direct access grants off again afterwards if you do not want a password grant in the realm.

### Dynamic client registration — last resort

Only for an application that neither speaks Client ID Metadata Documents nor takes a client id: it
reads `/.well-known/oauth-protected-resource` from this server, follows it to Keycloak, and registers
a client of its own on first use.

In Keycloak: **Realm settings → Client registration → Anonymous access policies → Trusted Hosts**.
In the platform's realm that policy is configured as

```
host-sending-registration-request-must-match: true
client-uris-must-match:                       true
trusted-hosts:                                (empty)
```

An empty host list with those two flags means no host is trusted, so anonymous registration is shut
completely. Add `localhost` and `127.0.0.1` to the list and clients can register themselves.

That is a real loosening — anyone who can reach Keycloak from a trusted host can then create a client
in the realm. What keeps it bounded is the rest of the policies, so leave them alone:
`Max Clients Limit` is 200, `Allowed Client Scopes` restricts new clients to the default scopes, and
`Consent Required` forces a consent screen on anything registered this way.

## 2b. Claude Desktop, concretely

Claude Desktop reaches a remote MCP server through `mcp-remote`, a stdio bridge that does the OAuth
dance and proxies the session. Its callback port is **derived from the server URL**, not picked at
random, so the redirect URI is stable and a hand-made client is enough — no dynamic registration.

`claude_desktop_config.json` (under
`%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Roaming\Claude\` for the Store build):

```json
"mcpServers": {
  "gaeco": {
    "command": "cmd",
    "args": ["/c", "npx", "-y", "mcp-remote@latest",
             "http://localhost:5029/mcp", "9413", "--allow-http",
             "--static-oauth-client-info", "{\"client_id\":\"mcp-client\"}"]
  }
}
```

- `cmd /c` — Claude Desktop spawns without a shell, and `npx` on Windows is a `.cmd`.
- the explicit `9413` pins the callback port, so the registered redirect URI never goes stale.
- `--allow-http` — the local server is not TLS.
- `--static-oauth-client-info` skips registration and uses the client created in section 2.

In Keycloak, `mcp-client` then needs exactly one redirect URI:

```
http://127.0.0.1:9413/oauth/callback
```

Tokens are cached in `~/.mcp-auth`, so the browser login happens once. Deleting that directory
forces it again, which is the quickest way to test a rights change end to end.

## 3. Being in a group that has rights

Authentication is not the end of it. The access rights that arrived from the AccessService are
granted to a group, and a user outside it sees an empty `list_use_cases` and nothing else — which is
correct behaviour and looks exactly like a broken login.

So the user you log in as has to be in a group that has rights in an assigned use case, and the group
has to have arrived on the user group topic (section 1), or the claim resolves to nothing.

## 4. Checking it

Without a token, `/mcp` should refuse and say where to go:

```powershell
curl.exe -i -X POST http://localhost:5029/mcp -H "Content-Type: application/json" `
  -H "Accept: application/json, text/event-stream" -d "{}"
```

```
HTTP/1.1 401 Unauthorized
WWW-Authenticate: Bearer resource_metadata="http://localhost:5029/.well-known/oauth-protected-resource/mcp", scope="openid profile mcp"
```

And that document has to describe the endpoint and name an authority the client can actually reach:

```json
{
  "resource": "http://localhost:5029/mcp",
  "authorization_servers": ["http://localhost:9345/realms/gaeco"],
  "scopes_supported": ["openid", "profile", "mcp"]
}
```

A token without `app-mcp` (or the resource URL) in `aud` gets the same 401 — the usual cause is a
client that lacks the scope `mcp` (section 1a).

`localhost:9345`, not `keycloak-server:8080`. The two are configured separately on purpose —
`Keycloak__ServerUrl` is how this service reaches Keycloak from inside the container network, and
`Keycloak__Authority` is the issuer the tokens carry and the address handed to clients. Swapping them
produces a login that fails in a way that looks like Keycloak's fault.
