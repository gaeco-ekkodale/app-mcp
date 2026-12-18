# Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
#
# This file is part of the gaeco platform system.
#
# Use of this file is governed by the terms of the license
# in LICENSE.md at the root of this repository.
# Unauthorized copying, modification, distribution, or use of this file,
# via any medium, is strictly prohibited except as expressly permitted
# under that license.

"""Demo check of the MCP service: the demo building (Medical Clinic), asked for the way an MCP client asks.

Run by start.bat demo after the core demo seed of the gaeco repository. The service writes
nothing and has no data of its own; this seed writes nothing either. As the realm's admin user (a token with
the audience app-mcp) it opens an MCP session, chooses the demo use case by its id with list_use_cases (the tool
takes the id) and waits until query_graph finds the building and its neighbours, i.e. the service has read the demo
graph from Kafka.
"""
import json
import os
import urllib.error
import urllib.request

import gaeco_demo as g

MCP = os.environ.get("MCP_URL", "http://mcp-server/mcp")


class Session:
    def __init__(self, admin):
        self.admin, self.headers, self.next_id = admin, {}, 1

    def rpc(self, method, params, notification=False):
        body = {"jsonrpc": "2.0", "method": method, "params": params}
        if not notification:
            body["id"] = self.next_id
            self.next_id += 1
        request = urllib.request.Request(MCP, data=json.dumps(body).encode(), method="POST", headers={
            "Authorization": f"Bearer {self.admin.get()}", "Content-Type": "application/json",
            "Accept": "application/json, text/event-stream", **self.headers})
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                if response.headers.get("Mcp-Session-Id"):
                    self.headers["Mcp-Session-Id"] = response.headers["Mcp-Session-Id"]
                text = response.read().decode()
        except urllib.error.HTTPError as error:
            raise g.Unavailable(f"{method}: HTTP {error.code} {error.read().decode()[:200]}") from error
        except OSError as error:
            raise g.Unavailable(f"{method}: {error}") from error
        if notification or not text.strip():
            return None
        # Streamable HTTP answers JSON or one server-sent event.
        data = next((line[5:] for line in text.splitlines() if line.startswith("data:")), text)
        answer = json.loads(data)
        if "error" in answer:
            raise SystemExit(f"ERROR: {method} failed: {answer['error']}")
        return answer["result"]

    def tool(self, name, arguments):
        result = self.rpc("tools/call", {"name": name, "arguments": arguments})
        text = "".join(c.get("text", "") for c in result.get("content", []) if c.get("type") == "text")
        return result.get("isError", False), result.get("structuredContent") or text


def main():
    admin = g.Admin(["core-use-case", "app-mcp"])
    building = g.demo_building_id()
    use_case = g.use_case_id(admin)

    def opened():
        session = Session(admin)
        session.rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                   "clientInfo": {"name": "gaeco-demo-seed", "version": "1"}})
        session.rpc("notifications/initialized", {}, notification=True)
        failed, answer = session.tool("list_use_cases", {"useCase": use_case})
        if failed:
            return "wait", f"list_use_cases: {str(answer)[:200]}"
        return session

    session = g.wait_until(f"the use case '{g.USE_CASE}' in the MCP service", opened)
    g.log(f"MCP: use case '{g.USE_CASE}' chosen.")

    def found():
        failed, answer = session.tool("query_graph", {
            "cypher": f"MATCH (a:Node {{Id: '{building}'}})-[]-(b:Node) RETURN DISTINCT b.Id"})
        if failed:
            return "wait", f"query_graph: {str(answer)[:200]}"
        result = json.loads(answer) if isinstance(answer, str) else answer
        classes = sorted({row[1].replace("#", "/").rsplit("/", 1)[-1] for row in result.get("rows", [])})
        return classes if "Address" in classes else ("wait", f"{g.DEMO_BUILDING} not read from Kafka yet")

    classes = g.wait_until(f"{g.DEMO_BUILDING} in the MCP service", found)
    g.log(f"MCP: query_graph finds {g.DEMO_BUILDING} with neighbours of the classes {', '.join(classes)}.")
    g.log("Connect an MCP client to http://localhost:5029/mcp, e.g. "
          "claude mcp add --transport http gaeco http://localhost:5029/mcp")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
