# JournalEntry.Update/SoftDelete take injected `now` (#4425)

**Goal:** Make `JournalEntry.Update` and `SoftDelete` deterministic like `Create` by passing `DateTime now` instead of calling `DateTime.UtcNow` in the domain.

1. Add `DateTime now` parameter to `Update` and `SoftDelete`; use it for `ModifiedAt`/`DeletedAt`.
2. `UpdateJournalEntryHandler` and `DeleteJournalEntryHandler` pass `DateTime.UtcNow` at the handler boundary (as `CreateJournalEntryHandler` does).
3. Update domain tests (`JournalEntryTests`, `SimpleJournalTests`) to pass a fixed `now` and assert exact `ModifiedAt`/`DeletedAt`.

Decision: handler tests keep checking behaviour only; exact timestamps are asserted at the domain level, where `now` is injectable (handlers have no clock abstraction, out of scope).

Validation: `dotnet build`, `dotnet format`, Journal tests.
