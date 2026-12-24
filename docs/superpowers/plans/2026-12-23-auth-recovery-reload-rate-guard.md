# Auth-recovery reload-rate guard (#4812)

## Problem
`client.ts` reset the auth-recovery counter on any authenticated 2xx, so one endpoint
returning 200 while `/api/auth/me` returns 401 pinned `nextRecoveryAttempt()` at 1 and the
silent -> interactive -> logout ladder never escalated (~20,000 reloads in 10 h).

## Design decisions
- Rate guard in `authRecovery.ts`, independent of the counter: every recovery start is logged
  in `sessionStorage` (`auth.recovery.log`); more than 5 within 2 minutes sets
  `auth.recovery.halted` (plus an in-memory mirror) and no redirect is started.
- While halted, `recoverAuth` and `handleMsalAuthEvent` do nothing (no reload loop possible);
  `AuthGuard` shows a sign-in screen and suppresses its auto-login. The user's click calls
  `resetAuthRecoveryHalt()` (clears halt, log, counter) and performs an interactive login.
- `client.ts` resets the counter only when `/api/auth/me` itself succeeds with an
  Authorization header (the unrelated-200 reset is removed). The rate log is never reset by
  responses.

## Steps (TDD)
1. Tests: laps with unrelated-200 counter resets stop after 5 redirects and halt; halted blocks
   MSAL escalation; window expiry; re-arm; single expired token still recovers.
2. Tests: client resets only on `/api/auth/me`; AuthGuard halted screen.
3. Implement in `authRecovery.ts`, `client.ts`, `AuthGuard.tsx`.
4. Validate: jest (auth, api), eslint on touched files, `npm run build`.
