# Microsoft.Identity.Web 3.16.0 bump (security, GHSA-699m-v2jh-245p)

Dependabot PR #4718 bumped only `Anela.Heblo.Application`; `Anela.Heblo.API` and
`Anela.Heblo.Adapters.Microsoft365` still pin 3.14.1, so restore fails with NU1605 (package downgrade).

Plan (done on the dependabot branch):
1. `Microsoft.Identity.Web` 3.14.1 -> 3.16.0 in API and Adapters.Microsoft365.
2. `Microsoft.Identity.Web.DownstreamApi` 3.14.1 -> 3.16.0 in API.
3. Verify `dotnet restore`/`build` without NU1605; CI green; staging smoke test (Entra login, Graph via the M365 adapter).
