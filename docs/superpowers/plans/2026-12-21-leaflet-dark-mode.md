# Leaflet dark-mode styling (ADR-006) — issue #4447

**Goal:** every colored element in `LeafletForm.tsx` and the two action buttons in `LeafletResult.tsx` gets a graphite `dark:` variant.

**Scope:** only these two files. No unrelated changes.

## Steps
1. `LeafletForm.tsx`: label/legend/radio labels `dark:text-graphite-text`; input `dark:bg-graphite-surface-2 dark:border-graphite-border dark:text-graphite-text dark:placeholder-graphite-faint`; char counter `dark:text-graphite-muted`.
2. Submit button: `bg-blue-600 text-white` is readable in dark mode; disabled state is `opacity-50` on white-on-blue, contrast unchanged in relation to the dark surface. Decision: no change.
3. `LeafletResult.tsx`: Copy / Regenerate buttons `dark:border-graphite-border dark:hover:bg-white/5 dark:text-graphite-text`.
4. Verify: leaflet jest tests, eslint, `npm run build`.

Tokens come from `tailwind.config.js` (graphite scale).
