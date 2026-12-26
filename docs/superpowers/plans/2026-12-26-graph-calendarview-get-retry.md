# GET-only retry for Graph calendarView (marketing calendar sync) — Implementation Plan

Issue: onpaj/Anela.Heblo#4638

**Goal:** Transient Graph 502/503/504 on `calendarView` must not fail the whole hourly marketing-calendar sync.

**Decision:** a dedicated read-only named client `MicrosoftGraphRead` with a Polly resilience handler
(`AddResilienceHandler`, as in Logeto/HomeAssistant/Shoptet). The shared `MicrosoftGraph` client has 7 consumers
that send POST/PATCH/DELETE/uploads, so it stays untouched (no retry → no replay of non-idempotent writes).
The handler additionally retries only GET/HEAD as defence in depth.

## Steps
1. `GraphHttpClients.cs`: client names, `GraphReadRetryOptions` (3 retries, 2 s exponential + jitter, `Retry-After` honoured and capped at 30 s), `AddGraphReadClient()`.
2. Register `MicrosoftGraphRead` in `AddMicrosoft365Adapter`; add `Microsoft.Extensions.Http.Resilience` package.
3. `OutlookCalendarSyncService.ListEventsAsync` / `GetEventAsync` use the read client; writes keep `MicrosoftGraph`.
4. Tests (`GraphReadClientRetryTests`): GET retried on 502/503/504 then succeeds; exhausted retries → `OutlookCalendarSyncException`; 404 not retried; POST/PATCH/DELETE not retried on the read client; shared client never retries.
5. Update `docs/processes/sync-marketing-calendar.md`.

Out of scope: logging date range/page count, narrowing range/page size.
