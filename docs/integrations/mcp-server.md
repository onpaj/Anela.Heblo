# MCP Server

The application exposes MCP tools for AI assistants to query catalog data, manufacturing orders, perform batch calculations, user-directory lookups, meeting notes, pricing simulations, month-grain reporting data (GA4, Shoptet, Flexi), read-only customer order lookups for customer care, and marketing ads (agents' data, proposals, agent runs and approvals).

## Available Tools

**Catalog (8)** — all require the `Products_Catalog` permission, except `GetProductMargins` which requires `Products_ProductMargins`.
- `GetCatalogList` — list products with filtering/pagination
- `GetCatalogDetail` — detailed product information
- `GetProductComposition` — product composition/ingredients
- `GetMaterialsForPurchase` — materials needed for purchase
- `GetAutocomplete` — product search for autocomplete
- `GetProductUsage` — product usage in compositions
- `GetWarehouseStatistics` — warehouse statistics
- `GetProductMargins` — product margins (M0/M1/M2 + monthly history); requires the Products_ProductMargins permission

**Manufacture Orders (3)** — require the `Manufacture_ManufactureOrders` permission.
- `GetManufactureOrders` — list manufacture orders with filtering
- `GetManufactureOrder` — single manufacture order details
- `GetCalendarView` — calendar view of manufacture orders

**Manufacture Batch (4)** — require the `Manufacture_BatchPlanning` permission.
- `GetBatchTemplate` — batch template for product
- `CalculateBatchBySize` — calculate batch by desired size
- `CalculateBatchByIngredient` — calculate batch by ingredient quantity
- `CalculateBatchPlan` — batch plan for multiple products

**User Management (1)** — requires the `Admin_Administration` permission.
- `GetGroupMembers` — Entra ID group members by group ID

**Knowledge Base (2)** — require the `Customer_KnowledgeBase` permission.
- `SearchKnowledgeBase` — semantic search over ingested documents, returns ranked chunks with source references
- `AskKnowledgeBase` — AI-generated answer grounded in company documents, returns prose answer with cited sources

**Process Docs (2)** — require the `Anela_ProcessDocs` permission.
- `ListProcesses` — catalog of module overviews and documented processes (name, kind, module, summary, related); `kind` accepts `module`, `sync`, `calculation` (alias `calc`), `feed`, `job` and `workflow` (alias `flow`), case-insensitive; optional `module` filters by module slug
- `GetProcessDoc` — full agent-facing doc for one process (data flow, formulas, config, quirks, code entry points); source is `docs/processes/`

**Operations:** after deploying this feature to an environment, grant `anela.process_docs.read` to the relevant groups in `/admin/access`. `seedGroups` in `access-matrix.json` only apply to a fresh database, so an already-provisioned environment (staging, production) won't pick the permission up automatically. Do not run `scripts/seed-authorization.sh --reset-group` to fix this — it clears and re-seeds that group's permissions from JSON, wiping any custom grants made since.

**Leaflet (1)** — requires the `Marketing_Leaflet` permission.
- `GenerateLeaflet` — generates a marketing leaflet in Czech Markdown using the knowledge base and historical leaflets as style references

**Meeting Notes (4)** — read-only; all require the `anela.meetings.read` permission. Per-meeting visibility (Public / Private / Restricted) is enforced per caller, same as the web UI.
- `ListMeetings` — list meetings (summary level: subject, summary, status, task counts; no raw transcript) with search, status filter, and pagination. Optional `includeSummary` (default `true`): set it to `false` for a compact list where `Summary` is `null` on every item, because full summaries can push a 20-item page past a client's tool-output limit. It changes the output only; `searchText` still matches the summary, and all other fields, paging, ordering and visibility stay the same
- `GetMeetingSummary` — summary and metadata of a single meeting (no raw transcript, no task detail)
- `GetMeetingTranscript` — full raw transcript text of a single meeting
- `GetMeetingTasks` — proposed task list extracted from a single meeting

**Pricing Simulator (6)** — require the `Finance_PriceAnalysis` permission (read); `SavePricingScenario` and `UpdatePricingScenarioProducts` require write. Stateless like the web UI: the caller carries the sparse override list from one `SimulatePricing` call to the next.
- `GetPricingBaseline` — current price, material/manufacturing cost, 12-month quantity and M0/M1 per product, plus portfolio totals
- `SimulatePricing` — apply a batch of edits (price, cost, target M0/M1 in CZK or %, forecast quantity) on top of an override list; returns recalculated rows (edited only by default), before/after totals and the new override list
- `ListPricingScenarios` — saved scenarios (summary level)
- `GetPricingScenario` — a saved scenario recalculated against today's catalog, including its override list and drift flags
- `SavePricingScenario` — create a scenario, or overwrite one by id as a whole (no delete tool — delete stays in the web UI)
- `UpdatePricingScenarioProducts` — partial update of a saved scenario: edit or remove individual products and/or rename it, keeping everything else (filter, other products and their drift snapshots); all-or-nothing on a failing edit

**Marketing Ads (15)** — data and proposals need `Marketing_Ads` (read; `SubmitAdProposal`, `ReviseAdProposal` and the agent-run tools need write). The chief's tools need `Marketing_AdApprovals` write; approve/reject additionally pass the approval-channel rules in the handler (MCP channel: also `Marketing_AdApprovalsViaMcp` read; service identities are always refused). Dates are `yyyy-MM-dd`, instants ISO-8601, proposal ids are integers, `agentRunId` is a GUID. A concurrent change returns `[MarketingAdsConcurrentChange] … reload (GetAdProposal) and retry`.
- `ListAdAccounts` — managed ad accounts, optional `platform` (GoogleAds, MetaAds, Sklik)
- `GetAdPerformance` — daily facts for one `platform` / `accountExternalId` / `level` (Campaign, AdGroup, Keyword, Ad) / `from`–`to`, optional `parentExternalId`, paged (`pageNumber`, `pageSize`)
- `GetAdSearchTerms` — search terms of one campaign or ad group (`parentLevel` + `parentExternalId`), `from`–`to`, optional `minCost`, `top` (default 200), highest cost first; Google Ads and Sklik only
- `GetBlendedPerformance` — real revenue ÷ total ad spend, `granularity` Daily or Monthly
- `GetAdChangeHistory` — change events; filters `platform`, `accountExternalId`, `since`/`until`, `origin` (Heblo / OutOfBand), `actorKind`; paged
- `GetAdGuardrails` — allowed actions, limits, autonomy modes, kill switch — propose within them
- `SubmitAdProposal` — `platform`, `accountExternalId`, `actionType` (AddNegativeKeyword, PauseAd), `actions` (`targetLevel`, `targetExternalId`, and for negative keywords `keywordText`, `matchType`), `reasoning`, optional `agentRunId`; returns id, version and the limits evaluation
- `ReviseAdProposal` — `proposalId` + `expectedVersion` + the complete new `actions` and `reasoning`
- `ListAdProposals` / `GetAdProposal` — filters `status`, `platform`, `onlyMine`, paged; full detail with rendered diffs
- `StartAgentRun` / `FinishAgentRun` — observability of the agents themselves (`agentName`, `dataScopesRead`; status, summary, `inputTokens`, `outputTokens`, `costCzk`)
- `ListPendingAdProposals` — the chief's "what's pending?", oldest first, numbered, with rendered diffs
- `ApproveAdProposal` / `RejectAdProposal` — `proposalId` + `version` (+ `reason` on reject)

**Service identities (agents):** agents connect to `/mcp` with their own client-credentials token. App-only callers are rate limited per `oid` (`Ads:AgentRateLimitPerMinute`, default 60 -> HTTP 429); people are not limited. Setup, grants and token instructions: `docs/integrations/marketing-agents-identity.md`.

**Reporting (3)** — read-only, month-grain reporting data mirrored into `Heblo_V3`. Permission is per **source** and enforced in the MediatR handlers (not in the tool), so it applies to any entry point: `Reporting_WebAnalytics` (GA4, `reporting.web_analytics.read`), `Reporting_Eshop` (Shoptet, `reporting.eshop.read`), `Reporting_Accounting` (Flexi, `reporting.accounting.read`). A caller only sees the datasets of sources they can read.
- `ListReportDatasets` — datasets the caller may read, with source, grain and data freshness (last sync, status)
- `DescribeReportDataset` — columns, period column, default sort and caveats of one dataset
- `QueryReportDataset` — filters (`eq`, `neq`, `gt`, `gte`, `lt`, `lte`, `in`, `between`, `contains`, `isNull`), sort, column projection, `limit` ≤ 1000 and `offset`; runs read-only with a 10 s statement timeout

The catalogue (17 datasets) lives in `Application/Features/Reporting/Catalog/`. Payroll, raw tables, per-customer rows and `v_product_pair_monthly` (17 s per month — needs materialising) are deliberately not exposed.

**Operations:** after deploy, grant the three roles in `/admin/access` (staging first, then production). `seedGroups` only apply to a fresh database.

**Customer Orders (2)**: read-only, for the Customer Care agent answering customer e-mails. Both tools require the `Customer_Orders` permission (`customer.orders.read`). The permission is enforced in the MediatR handlers, not in the tool. Data is read live from Shoptet with GET requests only, so nothing in the store is ever changed. Lookups are **exact match only** and always need the **customer e-mail** (case-insensitive), optionally with one complete order number. An order number without an e-mail is rejected with `[CustomerOrdersInvalidLookup]`, so a number alone never reveals another customer's order. Wildcards, partial or malformed values (the e-mail must be a plain ASCII address; Unicode IDN domains only in their `xn--` form) and listing across customers are rejected. When the order does not belong to the e-mail, `FindCustomerOrders` returns no orders and `GetCustomerOrder` returns `[CustomerOrderNotFound]`, the same answer as for a missing order.
- `FindCustomerOrders`: `customerEmail` (required), optional `orderNumber`, optional `limit` (1-10, default 5). Returns the newest orders first, with `TotalMatches` and `MoreOrdersMayExist`. Each order has its number, date, status, items (name, variant, quantity), total + currency, paid flag, payment method, shipping method and tracking (number, URL, shipment status) once a carrier label exists. If the shipments call fails, the order is still returned with `TrackingUnavailable: true`. A store timeout or an unreadable answer returns `[ShoptetApiError]`.
- `GetCustomerOrder`: `orderNumber` and `customerEmail` (both required). Returns the same fields plus `StatusHistory`, which contains only status-change entries (`Stav objednávky změněn na "…"`). Other history entries are never returned, including remarks that staff or the API flagged as `system` and "e-mail sent to …" lines. `StatusHistory` is oldest first and holds at most the **20 most recent** status changes; `StatusHistoryTruncated: true` means older changes were left out (noisy orders can flip status hundreds of times).

The tools never return the customer's e-mail, phone, addresses, notes or remarks, purchase prices or margins, the admin URL or the payment link. See `docs/processes/module-customer-orders.md`.

**Operations:** after deploying this feature, grant `customer.orders.read` in `/admin/access` (staging first, then production) to the group or service identity used by the Customer Care agent. `seedGroups` adds it only to `Spravce` on a fresh database. No Entra step is needed: the per-feature app roles in `access-matrix-entra.generated.json` are unused since the in-app permission cutover (`docs/processes/calc-permission-resolution.md`), so the in-app grant is the only step.

## Implementation

- Tool classes: `backend/src/Anela.Heblo.API/MCP/Tools/`
- Registration: `McpModule.cs` (`AddMcpServer` + `WithHttpTransport` + `WithTools`)
- Pattern: thin wrappers around MediatR handlers
- Error handling: `McpException` from `ModelContextProtocol` namespace
- Authentication: Microsoft Entra ID (same as the rest of the API)

## Tool Pattern

```csharp
[McpServerToolType]
public class CatalogTools
{
    [McpServerTool]
    public async Task<string> GetCatalogList([Description("...")] string query)
    {
        // Call MediatR, return JSON-serialized result
        // Throw McpException on errors
    }
}
```

## Endpoints

| Environment | URL |
|---|---|
| Production | `https://heblo.anela.cz/mcp` |
| Staging | `https://heblo.stg.anela.cz/mcp` |
| Local | `https://localhost:5001/mcp` |

Transport: stateless streamable HTTP (POST only, no `Mcp-Session-Id`; the `GET /mcp` SSE stream is not available). See [Stateless HTTP transport](#stateless-http-transport-decision-4591).  
SDK: [modelcontextprotocol/csharp-sdk](https://github.com/modelcontextprotocol/csharp-sdk)

## Client Setup

Add to `claude_desktop_config.json` (or equivalent MCP client config):

```json
{
  "mcpServers": {
    "anela-heblo": {
      "url": "https://heblo.anela.cz/mcp",
      "transport": "http",
      "authentication": {
        "type": "bearer",
        "token": "YOUR_ENTRA_ID_TOKEN"
      }
    }
  }
}
```

For local development use `https://localhost:5001/mcp`.

## Diagnostics — Bad-request telemetry

`McpBadRequestMiddleware` (see `backend/src/Anela.Heblo.API/MCP/McpBadRequestMiddleware.cs`) emits a single structured warning-level log entry to Application Insights whenever `/mcp` returns HTTP 400. The middleware observes both `GET` and `POST` responses.

**Event identity**
- `EventName`: `McpBadRequest` (shared by both channels)
- `EventId`: `5931` (GET) / `5932` (POST)
- Exception path: `EventName` `McpRequestException`, `EventId` `5933` (see **Exception-path telemetry** below)
- Log category: `Anela.Heblo.API.MCP.McpBadRequestMiddleware`
- Log level: `Warning`

**customDimensions**

| Key | Type | Notes |
|---|---|---|
| `HTTPMethod` | string | `GET` or `POST` |
| `Path` | string | Full request path including query string |
| `StatusCode` | int | Always `400` |
| `UserAgent` | string | `"(missing)"` sentinel when absent |
| `Origin` | string | `"(missing)"` sentinel when absent |
| `Accept` | string | `"(missing)"` sentinel when absent |
| `ContentType` | string | `"(missing)"` sentinel when absent |
| `McpSessionIdPresent` | bool | `false` if header absent or empty |
| `McpSessionIdPrefix` | string | First 8 chars of `Mcp-Session-Id`, or `"(missing)"` |
| `RemoteIp` | string | `Connection.RemoteIpAddress`, or `"(unknown)"`. May be the Azure Front Door IP until `ForwardedHeaders` middleware is wired — tracked separately. |
| `JsonRpcMethod` | string | JSON-RPC `method` of the rejected request (name only, cut at 100 characters), or `"(unknown)"` when it cannot be read. Emitted on GET and POST bad-request events. |
| `ElapsedMs` | double | Request duration |

**Not logged** (PII / secret hygiene): request body content (except the JSON-RPC method name; the body is read up to 64 KB), full `Mcp-Session-Id`, `Authorization`, `Cookie`, `X-Api-Key`.

**Canonical Kusto query**

```kusto
traces
| where customDimensions.EventName == "McpBadRequest"
| extend Method   = tostring(customDimensions.HTTPMethod),
         UA       = tostring(customDimensions.UserAgent),
         SidPres  = tobool(customDimensions.McpSessionIdPresent),
         SidPref  = tostring(customDimensions.McpSessionIdPrefix),
         Origin   = tostring(customDimensions.Origin),
         RemoteIp = tostring(customDimensions.RemoteIp),
         Elapsed  = todouble(customDimensions.ElapsedMs)
| summarize count(), avg(Elapsed), max(Elapsed) by bin(timestamp, 1h), Method, SidPres, UA
| order by timestamp desc
```

**Scanner/probe segregation query**

```kusto
traces
| where customDimensions.EventName == "McpBadRequest"
       and customDimensions.HTTPMethod == "POST"
| extend UA      = tostring(customDimensions.UserAgent),
         SidPres = tobool(customDimensions.McpSessionIdPresent),
         IP      = tostring(customDimensions.RemoteIp)
| where UA == "(missing)" and SidPres == false
| summarize probe_count = count() by bin(timestamp, 1h), IP
| order by probe_count desc
```

## Exception-path telemetry (EventId 5933)

`EventId` `5932` fires only when the pipeline returns 400 *normally*. Requests that throw inside the `/mcp` pipeline and are later mapped to 400 by `ArgumentExceptionHandler` / `ValidationExceptionHandler` never reach that code path, so the middleware logs them separately as `McpRequestException` (`EventId` `5933`, `Warning`) and rethrows the same exception instance.

`customDimensions` match the table above (`HTTPMethod`, `Path`, `UserAgent`, `Origin`, `Accept`, `ContentType`, `McpSessionIdPresent`, `McpSessionIdPrefix`, `RemoteIp`, `ElapsedMs`) with one addition:

| Key | Type | Notes |
|---|---|---|
| `ExceptionType` | string | Type name of the exception thrown in the pipeline |

`StatusCode` is not recorded, because the final status is decided by the exception handler after the middleware has logged.

**Runbook: a 400 rate on `/mcp` with no matching 5932 entries**

1. Confirm Production runs a build containing #4052 (`11091d4`).
2. POST a malformed body to `/mcp` on Staging and expect a 5932 or 5933 entry.
3. Query both events and correlate with `exceptions` by `operation_Id`:

```kusto
traces
| where customDimensions.EventId in ("5932", "5933")
| summarize count() by tostring(customDimensions.UserAgent), tostring(customDimensions.McpSessionIdPresent)
```

## Stateless HTTP transport (decision, #4591)

`McpModule` configures `.WithHttpTransport(o => o.Stateless = true)`.

**Why:** in the default stateful mode the SDK rejects every non-`initialize` POST that has no
`Mcp-Session-Id` with 400. ~49 % of `POST /mcp` were such requests (clients like the Claude
agent SDK do not keep a session between calls). In stateless mode every POST is self-contained.

**Trade-offs:**
- No server-to-client features: sampling, elicitation, unsolicited notifications and the
  `GET /mcp` SSE stream are unavailable. None of the current MCP tool classes use them (verified
  when the decision was made); a tool needing them requires revisiting this decision.
- No `Mcp-Session-Id` is issued, and `DELETE /mcp` session termination is not applicable.
- Rate limiting is unaffected: the `mcp-agent` policy on `MapMcp` is an ASP.NET Core middleware
  partitioned by the authenticated principal (service-principal object id), not by MCP session.
  In stateless mode each POST is one request and counts as one permit (stateful mode counted the
  same way per HTTP request), so the per-principal limit (`Ads:AgentRateLimitPerMinute`) still applies.
  Clients that now succeed instead of failing with 400 will count toward the limit.

**Diagnostics:** the bad-request log (EventId 5932) now includes `JsonRpcMethod` (method name only,
never params/arguments; `(unknown)` if the body is missing or unparsable).

Test: `McpStatelessTransportTests` (session-less POST returns 200).

## Tests

- Location: `backend/test/Anela.Heblo.Tests/MCP/Tools/`
- Coverage: 123 test methods (parameter mapping, JSON serialization, error handling)
- See existing test files for patterns.
