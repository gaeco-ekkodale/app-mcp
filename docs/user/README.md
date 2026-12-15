# Using the MCP Service

The MCP Service has no user interface of its own. It lets an LLM client (Claude, the MCP Inspector, any
MCP client) answer questions about gaeco building data, and only about the part you may see: you
connect the client to the service, log in with your gaeco account, and ask.

- The client can list the use cases you may work in (`list_use_cases`); the one you choose is the
  lens for the conversation.
- The answers come from four read-only tools; nothing you ask changes any data.
- What a query returns is decided by your user groups and the chosen use case: data you may not see
  is not there for the client either.

How an admin sets up the login for MCP clients (Claude Desktop among them) is in
[Keycloak](../developer/07-keycloak.md). Using gaeco in general:
[user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user).
