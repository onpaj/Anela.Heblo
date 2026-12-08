# LeafletGenerationRepository coverage gap (#4628)

**Goal:** Cover `GetGenerationsPagedAsync`'s `hasFeedback` tri-state filter and sort switch in
`backend/src/Anela.Heblo.Persistence/Features/Leaflet/LeafletGenerationRepository.cs`.

**Scope decision (unattended run):** Per the grooming comment on #4628, the `AlreadySubmitted`
and `NotFound` paths of `UpdateFeedbackAsync` are already tested in
`LeafletGenerationRepositoryTests`, so they are out of scope. Test-only change; no production code
or process behaviour changes.

**Approach:** Extend the existing EF Core in-memory test class
`backend/test/Anela.Heblo.Tests/Features/Leaflet/LeafletGenerationRepositoryTests.cs`.

## Tasks

1. `hasFeedback` filter — seed rows with both / precision-only / style-only / no scores;
   assert `true` → 3 scored rows, `false` → only the 2 rows with neither score, `null` → all 5.
   - Check: three `[Fact]`s pass.
2. Sort switch — seed 3 rows whose precision, style and CreatedAt orders are all different
   permutations (so all six key/direction sequences are distinct); a `[Theory]` covers
   `PrecisionScore`/`StyleScore`/`CreatedAt`/unknown key × asc/desc. Non-null scores only, so the
   test doesn't depend on provider-specific NULL ordering.
   - Check: all theory cases pass.
3. Validation — `dotnet build` + `dotnet format`, run
   `dotnet test --filter "FullyQualifiedName~LeafletGenerationRepositoryTests"`.
