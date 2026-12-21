# Dashboard: remove dead autoShow branch from tile visibility filter

Issue: onpaj/Anela.Heblo#4488 (scope narrowed per the grooming comment).

## Why
`GetTileDataHandler` already returns only visible tiles, so the client-side
`tile.autoShow && userSetting?.isVisible !== false` branch is dead. The filter itself must stay:
after a settings save both queries are invalidated and, until `useTileData` refetches, it hides a
just-toggled tile.

## Steps
1. `Dashboard.tsx`: filter becomes `userTileSettings[tile.tileId]?.isVisible === true`; add comments
   explaining the transitional override and the displayOrder sort.
2. `Dashboard.test.tsx`: replace the autoShow tests with tests that a tile absent from settings is
   hidden and that `isVisible: false` hides a tile present in tile data.
3. Validate: jest for Dashboard, eslint, `npm run build`.

## Out of scope
Backend changes, removing the filter, the `autoShow` field itself.
