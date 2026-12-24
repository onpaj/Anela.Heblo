import {
  EventMessage,
  EventType,
  InteractionRequiredAuthError,
  InteractionType,
  IPublicClientApplication,
} from "@azure/msal-browser";
import { apiRequest, loginRedirectRequest } from "./msalConfig";
import { UserStorage } from "./userStorage";
import { clearTokenCache } from "../api/client";

/**
 * Automatic recovery from 401 responses, with a loop breaker.
 *
 * Background: a 401 means the access token MSAL handed us was rejected (expired,
 * stale, or unusable). The naive recovery — always redirect with `prompt: "none"`
 * (silent SSO) — cannot recover when the Azure session / refresh token is also gone:
 * Azure returns `login_required`, the app comes back, fires the same calls, gets 401
 * again, and redirects with `prompt: "none"` again — an infinite redirect loop. Only a
 * manual logout (which clears MSAL's localStorage cache) breaks it.
 *
 * This module escalates instead of looping:
 *   attempt 1 -> silent SSO (`prompt: "none"`) — invisible for the common expiry case
 *   attempt 2 -> interactive (`prompt: "select_account"`) — forces a fresh sign-in
 *   attempt 3 -> `logoutRedirect` — fully clears the stale MSAL cache (the manual fix)
 *
 * The attempt counter lives in `sessionStorage` so it survives the redirect round-trip
 * (a module-level boolean would reset to its initial value on every page reload and
 * could never count across reloads). A module-level flag still dedupes the burst of
 * concurrent 401s within a single page load.
 */

const RECOVERY_KEY = "auth.recovery";
const RETURN_URL_KEY = "auth.returnUrl";

/**
 * If the previous recovery attempt is older than this, treat the new 401 as a fresh
 * incident (reset the counter). Prevents a legitimate token expiry hours later from
 * being mistaken for the next step of an active loop.
 */
const STALE_ATTEMPT_MS = 2 * 60 * 1000;

/**
 * Reload-rate guard. The attempt counter above can be pinned at 1 by anything that
 * resets it (e.g. an unrelated 200 response), so it alone cannot stop a loop. This guard
 * is independent: it logs every recovery start and, when more than
 * MAX_RECOVERIES_IN_WINDOW happen within RECOVERY_WINDOW_MS, halts recovery entirely
 * and leaves the user on a sign-in screen (manual action required).
 */
const RECOVERY_LOG_KEY = "auth.recovery.log";
const RECOVERY_HALTED_KEY = "auth.recovery.halted";
const RECOVERY_WINDOW_MS = 2 * 60 * 1000;
const MAX_RECOVERIES_IN_WINDOW = 5;
const MAX_SILENT_ATTEMPT = 1;
const MAX_INTERACTIVE_ATTEMPT = 2;

interface RecoveryState {
  count: number;
  ts: number;
}

// Dedupes the burst of concurrent 401s within one page load.
let redirectInFlight = false;

const readState = (): RecoveryState | null => {
  try {
    const raw = sessionStorage.getItem(RECOVERY_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as RecoveryState;
    if (typeof parsed?.count !== "number" || typeof parsed?.ts !== "number") {
      return null;
    }
    return parsed;
  } catch {
    return null;
  }
};

const writeState = (state: RecoveryState): void => {
  try {
    sessionStorage.setItem(RECOVERY_KEY, JSON.stringify(state));
  } catch {
    // sessionStorage unavailable (private mode / quota) — degrade gracefully.
  }
};

const clearRecoveryCounter = (): void => {
  try {
    sessionStorage.removeItem(RECOVERY_KEY);
  } catch {
    // ignore
  }
};

// In-memory mirror of the halted flag, so that once the guard has tripped it stays halted for
// this page load even if sessionStorage is unavailable, and so the UI can subscribe to changes.
// NOTE: tripping the guard itself needs a working sessionStorage — the rate log is persisted
// there across reloads. If it cannot be read or written, the guard cannot detect a reload loop
// (fail-open: recovery proceeds as before the guard existed) and an error is logged.
let recoveryHalted = false;
const haltListeners = new Set<() => void>();

const notifyHaltListeners = (): void => {
  haltListeners.forEach((listener) => listener());
};

/** True once the reload-rate guard has tripped; recovery is disabled until the user acts. */
export const isAuthRecoveryHalted = (): boolean => {
  if (recoveryHalted) return true;
  try {
    return sessionStorage.getItem(RECOVERY_HALTED_KEY) === "1";
  } catch {
    return false;
  }
};

/** Subscribe to halted-state changes (for the sign-in screen). Returns an unsubscribe. */
export const subscribeAuthRecoveryHalted = (listener: () => void): (() => void) => {
  haltListeners.add(listener);
  return () => {
    haltListeners.delete(listener);
  };
};

const haltRecovery = (): void => {
  recoveryHalted = true;
  try {
    sessionStorage.setItem(RECOVERY_HALTED_KEY, "1");
  } catch {
    // ignore — in-memory flag still applies for this page load
  }
  console.error("🔐 Auth recovery halted: too many recoveries in a short time");
  notifyHaltListeners();
};

const readRecoveryLog = (): number[] => {
  try {
    const raw = sessionStorage.getItem(RECOVERY_LOG_KEY);
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? parsed.filter((t) => typeof t === "number") : [];
  } catch (error) {
    console.error("🔐 Auth recovery rate log could not be read; reload-rate guard is inactive", error);
    return [];
  }
};

/**
 * Record a recovery start and report whether the rate limit has been exceeded.
 * Exported for unit testing.
 * @public Consumed by tests via dynamic require (invisible to knip).
 */
export const recordRecoveryAndCheckRate = (now: number): boolean => {
  const recent = readRecoveryLog().filter((t) => now - t < RECOVERY_WINDOW_MS);
  recent.push(now);
  try {
    sessionStorage.setItem(RECOVERY_LOG_KEY, JSON.stringify(recent));
  } catch (error) {
    console.error("🔐 Auth recovery rate log could not be written; reload-rate guard is inactive", error);
  }
  return recent.length > MAX_RECOVERIES_IN_WINDOW;
};

/**
 * Reset the recovery counter. Call this on a successful authenticated response so the
 * next token expiry restarts recovery from the silent path.
 * Does NOT touch redirectInFlight — that flag must stay true until the page reloads
 * to prevent a concurrent successful response from re-enabling the burst-dedup guard
 * while a redirect is already in flight.
 */
export const resetAuthRecoveryCounter = (): void => {
  clearRecoveryCounter();
};

/**
 * Full reset: clear both the sessionStorage counter and the in-flight flag.
 * Call this only when recovery truly ends (e.g. before logoutRedirect or in tests).
 * @public Consumed by tests via dynamic require (invisible to knip).
 */
export const clearAuthRecoveryState = (): void => {
  redirectInFlight = false;
  clearRecoveryCounter();
};

/**
 * Re-arm recovery after the reload-rate guard halted it. Call when the user explicitly
 * chooses to sign in again: clears the halted flag and the rate log as well.
 */
export const resetAuthRecoveryHalt = (): void => {
  recoveryHalted = false;
  try {
    sessionStorage.removeItem(RECOVERY_HALTED_KEY);
    sessionStorage.removeItem(RECOVERY_LOG_KEY);
  } catch {
    // ignore
  }
  clearAuthRecoveryState();
  notifyHaltListeners();
};

const saveReturnUrl = (): void => {
  const returnUrl = window.location.pathname + window.location.search;
  if (returnUrl && returnUrl !== "/") {
    try {
      localStorage.setItem(RETURN_URL_KEY, returnUrl);
    } catch {
      // ignore
    }
  }
};

/**
 * Determine which recovery step this 401 should trigger, advancing (and persisting)
 * the attempt counter. Exported for unit testing.
 * @public Consumed by tests via dynamic require (invisible to knip).
 */
export const nextRecoveryAttempt = (now: number, minAttempt: number = 1): number => {
  const prev = readState();
  const isRecent = prev !== null && now - prev.ts < STALE_ATTEMPT_MS;
  const attempt = Math.max(isRecent ? prev!.count + 1 : 1, minAttempt);
  writeState({ count: attempt, ts: now });
  return attempt;
};

/**
 * Dedupe guard + shared session cleanup for the start of a recovery redirect. Returns
 * false (and does nothing) if a redirect is already in flight.
 * Clears app-level session state only — MSAL's own PKCE state is left intact for the
 * in-flight auth code exchange.
 */
const beginRecoveryRedirect = (): boolean => {
  if (redirectInFlight || isAuthRecoveryHalted()) return false;
  // Reload-rate guard: independent of the attempt counter, which unrelated 200s can reset.
  if (recordRecoveryAndCheckRate(Date.now())) {
    haltRecovery();
    return false;
  }
  redirectInFlight = true;

  UserStorage.clearUserInfo();
  clearTokenCache();
  saveReturnUrl();
  return true;
};

/**
 * Recover from a 401 by re-authenticating, escalating across attempts so a dead session
 * cannot spin the app in an infinite redirect loop.
 */
export const recoverAuth = (instance: IPublicClientApplication): void => {
  if (!beginRecoveryRedirect()) return;

  const attempt = nextRecoveryAttempt(Date.now());

  if (attempt <= MAX_SILENT_ATTEMPT) {
    console.log("🔐 Auth recovery: attempting silent SSO (prompt: none)");
    instance
      .loginRedirect({ ...apiRequest, prompt: "none" })
      .catch((error) => {
        console.warn("🔐 Silent SSO redirect failed to start, escalating:", error);
        escalateInteractive(instance);
      });
    return;
  }

  if (attempt <= MAX_INTERACTIVE_ATTEMPT) {
    escalateInteractive(instance);
    return;
  }

  escalateLogout(instance);
};

/**
 * React to MSAL redirect results: when our own `prompt: "none"` redirect bounces back
 * with `login_required` (an InteractionRequiredAuthError on a redirect-type
 * LOGIN_FAILURE), escalate straight to interactive login instead of waiting for the
 * next 401 lap. This breaks the silent-redirect loop at Entra's own answer,
 * independent of the attempt counter's state.
 */
export const handleMsalAuthEvent = (
  instance: IPublicClientApplication,
  event: EventMessage,
): void => {
  const isRedirectLoginFailure =
    event.eventType === EventType.LOGIN_FAILURE &&
    event.interactionType === InteractionType.Redirect &&
    event.error instanceof InteractionRequiredAuthError;
  if (!isRedirectLoginFailure) return;

  if (!beginRecoveryRedirect()) return;

  // The silent rung has already been consumed — this event IS its failure. Never
  // retry prompt:none here (that is the loop), so floor the attempt at the
  // interactive rung even if the counter was wiped.
  const attempt = nextRecoveryAttempt(Date.now(), MAX_INTERACTIVE_ATTEMPT);

  if (attempt <= MAX_INTERACTIVE_ATTEMPT) {
    escalateInteractive(instance);
    return;
  }

  escalateLogout(instance);
};

const escalateLogout = (instance: IPublicClientApplication): void => {
  // Attempts exhausted: the stale MSAL session can't be recovered silently or via
  // re-consent. Fully clear it — this is the automated equivalent of a manual logout,
  // which is the only thing known to break the loop.
  console.warn("🔐 Auth recovery: attempts exhausted, clearing MSAL session via logout");
  clearAuthRecoveryState();
  instance
    .logoutRedirect({ postLogoutRedirectUri: window.location.origin })
    .catch((error) => {
      console.error("❌ logoutRedirect failed during auth recovery:", error);
      window.location.href = "/";
    });
};

const escalateInteractive = (instance: IPublicClientApplication): void => {
  console.log("🔐 Auth recovery: escalating to interactive login (select_account)");
  instance
    .loginRedirect({ ...loginRedirectRequest, prompt: "select_account" })
    .catch((error) => {
      console.error("❌ Interactive login redirect failed during auth recovery:", error);
      clearAuthRecoveryState();
      window.location.href = "/";
    });
};
