# Error message placeholders (Heblo#4840)

Goal: `formatMessage` in `frontend/src/utils/errorHandler.ts` renders both `{{key}}` and `{key}` placeholders without stray braces.

1. Replace the single-brace regex with one matching `{{key}}` first, then `{key}`; escape the key and use a replacer function.
2. Add unit tests for the issue's acceptance criteria 1-5 in `errorHandler.test.ts`.
3. Validate: `npm test -- errorHandler`, `npm run build`, `npm run lint`.
4. Acceptance criterion 6 (staging check) is for IT-Tester.
