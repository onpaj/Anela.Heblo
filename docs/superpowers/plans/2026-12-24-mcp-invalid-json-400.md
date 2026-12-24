# POST /mcp invalid JSON -> 400 (#4830)

Goal: empty, non-JSON or truncated JSON body on POST /mcp returns 400 instead of 500.

Decision: catch `JsonException` in `McpBadRequestMiddleware.HandlePostAsync` (scoped to POST /mcp only),
unless the response has already started (then it falls through to the existing 5933 log and rethrow).
Response: JSON-RPC 2.0 `-32700 Parse error`, `id: null`, no exception details. The existing
post-pipeline 400 check then logs it once as 5932 McpBadRequest (no body logged).

Tests (McpBadRequestMiddlewareTests): empty / non-JSON / truncated -> 400 + -32700 + one 5932 log;
response already started -> rethrow; non-MCP path unchanged.
