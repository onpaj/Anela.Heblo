# LeafletGenerationRepository feedback guard tests (#4431)

Tests only, no production changes.

1. Add `backend/test/Anela.Heblo.Tests/Persistence/Features/Leaflet/LeafletGenerationRepositoryTests.cs` using the repo convention (EF Core InMemory `ApplicationDbContext`, as in `TransportBoxUniquenessTests`).
2. Cover `UpdateFeedbackAsync`: missing id -> NotFound; existing PrecisionScore / StyleScore -> AlreadySubmitted with stored values unchanged (verified via a fresh context); clean -> Updated and persisted.
3. Cover `GetGenerationsPagedAsync` hasFeedback false / true / null.
4. Verify: `dotnet build`, `dotnet format --verify-no-changes`, `dotnet test --filter FullyQualifiedName~LeafletGenerationRepositoryTests`.
