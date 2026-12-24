# Strip URL fragment from App Insights page views (#4813)

**Goal:** Page views must not record the URL fragment (`#code=...`, `#error=...`).

**Cause:** `AppInsightsProvider` calls `trackPageView({ name })` without `uri`; the SDK then falls back to `window.location.href`, which includes the fragment.

**Plan**
1. Add a failing unit test (`frontend/src/telemetry/__tests__/AppInsightsProvider.test.tsx`) rendering the provider in a `MemoryRouter` at a URL with query and fragment, expecting `trackPageView` called with `uri: pathname + search`.
2. Pass `uri: location.pathname + location.search` in `AppInsightsProvider.tsx`. Effect dependencies stay `[location.pathname]` (no behaviour change; documented with an eslint-disable comment).
3. Run `npm test` for the telemetry folder, `npm run build`, `npm run lint`.

**Out of scope:** any other telemetry changes.
