# MCP stateless HTTP transport (#4591)

1. `McpModule`: `.WithHttpTransport(o => o.Stateless = true)` (verified no tool uses sampling/elicitation/notifications/SSE).
2. Integration test `McpStatelessTransportTests`: session-less POST returns 200.
3. `McpBadRequestMiddleware`: buffer POST body, log JSON-RPC `method` only on 400, rewind; unit tests.
4. Document decision and trade-offs in `docs/integrations/mcp-server.md`.
5. Rate limit: policy is principal-based on the endpoint (not session-based) — unaffected; existing `McpAgentRateLimitingTests` cover partitioning.
