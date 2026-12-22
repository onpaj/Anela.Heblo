# Move ERP document stamping into ManufactureOrder (#4774)

Behaviour-preserving refactor.

1. Add `ManufactureOrder.ApplyErpDocuments(stampedAtUtc, ...)` stamping the ERP order numbers and the five ABRA Flexi
   document codes. A non-null code sets the code and its date; null leaves both untouched.
2. `UpdateManufactureOrderStatusHandler` calls it right after `ChangeState()` (same position as the old inline blocks,
   before note, conditions capture, inventory write-down, persist and catalog refresh). Weight/manual-action
   assignments stay inline (out of scope).
3. One timestamp is read from `TimeProvider` per call instead of one per field; values are identical in practice.
4. Unit tests in `ManufactureOrderApplyErpDocumentsTests` cover every code/date pair (provided / not provided).
   Existing handler tests are unchanged.
5. Validate: `dotnet build`, `dotnet format`, backend tests.
