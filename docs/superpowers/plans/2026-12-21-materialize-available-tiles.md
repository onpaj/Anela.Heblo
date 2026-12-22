# Materialize tiles in GetAvailableTilesHandler (#4473)

1. Add a failing test: enumerating `Tiles` twice returns the same instances and is an array.
2. Append `.ToArray()` to the projection in `GetAvailableTilesHandler`, consistent with `GetTileDataHandler`.
3. Run `dotnet build`, `dotnet format`, and the Dashboard tests.
