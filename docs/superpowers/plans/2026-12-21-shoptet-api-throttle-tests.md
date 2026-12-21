# ShoptetApiThrottle unit tests (#4522)

Goal: cover constructor validation, pacing, `Penalize` no-op / wins, and the Penalize-between-sleep-and-claim interaction, deterministically.

1. Add an `internal` constructor to `ShoptetApiThrottle` taking a `TimeProvider` and an optional `beforeClaim` hook (test seam, no behaviour change; the public constructor uses `TimeProvider.System`). `Task.Delay` goes through the provider.
2. Add fake-clock tests (`FakeTimeProvider`, already referenced) in `ShoptetApiThrottleTests`: pacing at 2 req/s, earlier penalty is a no-op, longer penalty wins, penalty landing before the CAS claim wins. Constructor test already existed.
3. Validate: `dotnet test` for the Shoptet adapter tests, `dotnet format`.
