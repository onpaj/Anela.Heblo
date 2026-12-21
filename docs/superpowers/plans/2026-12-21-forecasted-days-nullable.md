# CalculateForecastedDays returns `decimal?` (issue #4485)

**Goal:** remove the `decimal.MaxValue` sentinel from `PackingMaterial.CalculateForecastedDays`.

**Decisions**
- Domain returns `null` when there is no consumption history (`0` when stock is empty, as before).
- Rounding to 1 decimal stays in the two application handlers (display concern); only non-null values are rounded, so DTO output is unchanged.
- `PackingMaterialMapper.ToDto` already takes `decimal?`; no change needed. Other callers pass `null` literally.

**Steps**
1. Change `PackingMaterial.CalculateForecastedDays` to `decimal?`.
2. Update `GetPackingMaterialsListHandler` and `UpdatePackingMaterialQuantityHandler` (no sentinel compare).
3. Add `PackingMaterialForecastedDaysTests` (null, only increases, zero stock, average case).
4. Build, format, run PackingMaterial tests.
