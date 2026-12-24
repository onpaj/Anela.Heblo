import {
  EventMessage,
  EventType,
  InteractionType,
  IPublicClientApplication,
} from "@azure/msal-browser";

// Mock dependencies (hoisted). These apply to fresh requires under jest.resetModules too.
jest.mock("../../api/client", () => ({
  clearTokenCache: jest.fn(),
}));

jest.mock("../userStorage", () => ({
  UserStorage: {
    clearUserInfo: jest.fn(),
  },
}));

jest.mock("../msalConfig", () => ({
  apiRequest: {
    scopes: ["api://backend-client-id/.default"],
  },
  loginRedirectRequest: {
    scopes: ["User.Read", "openid", "profile"],
    prompt: "select_account",
  },
}));

const RECOVERY_KEY = "auth.recovery";

const makeInstance = () => {
  const loginRedirect = jest.fn().mockResolvedValue(undefined);
  const logoutRedirect = jest.fn().mockResolvedValue(undefined);
  const instance = { loginRedirect, logoutRedirect } as unknown as IPublicClientApplication;
  return { instance, loginRedirect, logoutRedirect };
};

// Each require() under resetModules gives a fresh module (redirectInFlight === false),
// while sessionStorage persists across requires — exactly like a real page reload.
const loadModule = () => require("../authRecovery");

const seedRecoveryState = (count: number, ts: number) => {
  sessionStorage.setItem(RECOVERY_KEY, JSON.stringify({ count, ts }));
};

describe("authRecovery", () => {
  beforeEach(() => {
    jest.clearAllMocks();
    jest.resetModules();
    sessionStorage.clear();
    localStorage.clear();
  });

  describe("nextRecoveryAttempt", () => {
    it("starts at attempt 1 with no prior state", () => {
      const { nextRecoveryAttempt } = loadModule();
      expect(nextRecoveryAttempt(1_000)).toBe(1);
    });

    it("increments when the previous attempt is recent", () => {
      const { nextRecoveryAttempt } = loadModule();
      expect(nextRecoveryAttempt(1_000)).toBe(1);
      expect(nextRecoveryAttempt(2_000)).toBe(2);
      expect(nextRecoveryAttempt(3_000)).toBe(3);
    });

    it("resets to attempt 1 when the previous attempt is stale", () => {
      const { nextRecoveryAttempt } = loadModule();
      expect(nextRecoveryAttempt(1_000)).toBe(1);
      // > 2 minutes later: a fresh incident, not a continuing loop
      expect(nextRecoveryAttempt(1_000 + 2 * 60 * 1000 + 1)).toBe(1);
    });
  });

  describe("recoverAuth escalation", () => {
    it("first 401 attempts silent SSO (prompt: none)", () => {
      const { recoverAuth } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      recoverAuth(instance);

      expect(loginRedirect).toHaveBeenCalledTimes(1);
      expect(loginRedirect).toHaveBeenCalledWith(
        expect.objectContaining({ prompt: "none" }),
      );
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("second 401 (after a recent silent attempt) escalates to interactive select_account", () => {
      seedRecoveryState(1, Date.now());
      const { recoverAuth } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      recoverAuth(instance);

      expect(loginRedirect).toHaveBeenCalledTimes(1);
      expect(loginRedirect).toHaveBeenCalledWith(
        expect.objectContaining({ prompt: "select_account" }),
      );
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("third 401 clears the stale MSAL session via logoutRedirect", () => {
      seedRecoveryState(2, Date.now());
      const { recoverAuth } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      recoverAuth(instance);

      expect(logoutRedirect).toHaveBeenCalledTimes(1);
      expect(loginRedirect).not.toHaveBeenCalled();
    });

    it("dedupes a burst of concurrent 401s within a single page load", () => {
      const { recoverAuth } = loadModule();
      const { instance, loginRedirect } = makeInstance();

      recoverAuth(instance);
      recoverAuth(instance);
      recoverAuth(instance);

      // Only the first 401 triggers a redirect; the rest are guarded.
      expect(loginRedirect).toHaveBeenCalledTimes(1);
    });
  });

  describe("handleMsalAuthEvent", () => {
    const makeLoginFailureEvent = (
      overrides: Partial<EventMessage> = {},
    ): EventMessage => {
      // Re-require after jest.resetModules() so the error is an instance of the SAME
      // InteractionRequiredAuthError class the freshly loaded authRecovery module
      // checks against with instanceof.
      const { InteractionRequiredAuthError } = require("@azure/msal-browser");
      return {
        eventType: EventType.LOGIN_FAILURE,
        interactionType: InteractionType.Redirect,
        error: new InteractionRequiredAuthError("login_required"),
        payload: null,
        timestamp: 0,
        ...overrides,
      } as EventMessage;
    };

    it("escalates to interactive login when a redirect login fails with InteractionRequiredAuthError", () => {
      // The silent prompt:none redirect just bounced back with login_required —
      // its failure IS this event, so the next rung is interactive.
      seedRecoveryState(1, Date.now());
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      handleMsalAuthEvent(instance, makeLoginFailureEvent());

      expect(loginRedirect).toHaveBeenCalledTimes(1);
      expect(loginRedirect).toHaveBeenCalledWith(
        expect.objectContaining({ prompt: "select_account" }),
      );
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("goes interactive even when the recovery counter was wiped", () => {
      // Even with no recorded silent attempt, a redirect that came back with
      // login_required must never retry prompt:none — that is the loop.
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect } = makeInstance();

      handleMsalAuthEvent(instance, makeLoginFailureEvent());

      expect(loginRedirect).toHaveBeenCalledTimes(1);
      expect(loginRedirect).toHaveBeenCalledWith(
        expect.objectContaining({ prompt: "select_account" }),
      );
    });

    it("clears the MSAL session via logoutRedirect when interactive login also failed", () => {
      seedRecoveryState(2, Date.now());
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      handleMsalAuthEvent(instance, makeLoginFailureEvent());

      expect(logoutRedirect).toHaveBeenCalledTimes(1);
      expect(loginRedirect).not.toHaveBeenCalled();
    });

    it("ignores silent (non-redirect) token failures", () => {
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      handleMsalAuthEvent(
        instance,
        makeLoginFailureEvent({ interactionType: InteractionType.Silent }),
      );

      expect(loginRedirect).not.toHaveBeenCalled();
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("ignores redirect login failures with other errors (e.g. user cancelled)", () => {
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      handleMsalAuthEvent(
        instance,
        makeLoginFailureEvent({ error: new Error("access_denied") }),
      );

      expect(loginRedirect).not.toHaveBeenCalled();
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("ignores unrelated event types", () => {
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      handleMsalAuthEvent(
        instance,
        makeLoginFailureEvent({ eventType: EventType.LOGIN_SUCCESS }),
      );

      expect(loginRedirect).not.toHaveBeenCalled();
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("dedupes against a redirect already in flight", () => {
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect } = makeInstance();

      handleMsalAuthEvent(instance, makeLoginFailureEvent());
      handleMsalAuthEvent(instance, makeLoginFailureEvent());

      expect(loginRedirect).toHaveBeenCalledTimes(1);
    });
  });

  describe("clearAuthRecoveryState", () => {
    it("resets the counter so the next 401 recovers from the silent path again", () => {
      seedRecoveryState(2, Date.now());
      const { clearAuthRecoveryState, recoverAuth } = loadModule();
      const { instance, loginRedirect } = makeInstance();

      clearAuthRecoveryState();
      recoverAuth(instance);

      expect(loginRedirect).toHaveBeenCalledWith(
        expect.objectContaining({ prompt: "none" }),
      );
      expect(sessionStorage.getItem(RECOVERY_KEY)).not.toBeNull();
    });
  });

  describe("reload-rate guard", () => {
    it("stops recovering after the threshold when an unrelated 200 keeps resetting the counter", () => {
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      // Each lap is a fresh page load (fresh module, persisted sessionStorage): the
      // unrelated endpoint returns 200 and resets the counter, /api/auth/me returns 401.
      const MAX = 5;
      for (let lap = 0; lap < MAX + 3; lap++) {
        jest.resetModules();
        const mod = loadModule();
        mod.resetAuthRecoveryCounter();
        mod.recoverAuth(instance);
      }

      // Counter was pinned at the silent rung, but the guard cut the loop off.
      expect(loginRedirect).toHaveBeenCalledTimes(MAX);
      expect(loginRedirect).toHaveBeenCalledWith(expect.objectContaining({ prompt: "none" }));
      expect(logoutRedirect).not.toHaveBeenCalled();
      expect(loadModule().isAuthRecoveryHalted()).toBe(true);
    });

    it("notifies subscribers when it trips, so the sign-in screen can be shown", () => {
      const { subscribeAuthRecoveryHalted } = loadModule();
      const MAX_RECOVERIES_IN_WINDOW = 5;
      const { instance } = makeInstance();
      const listener = jest.fn();
      subscribeAuthRecoveryHalted(listener);

      for (let lap = 0; lap <= MAX_RECOVERIES_IN_WINDOW; lap++) {
        jest.resetModules();
        const mod = loadModule();
        mod.subscribeAuthRecoveryHalted(listener);
        mod.resetAuthRecoveryCounter();
        mod.recoverAuth(instance);
      }

      expect(listener).toHaveBeenCalled();
    });

    it("also blocks MSAL login-failure escalation once halted", () => {
      sessionStorage.setItem("auth.recovery.halted", "1");
      const { handleMsalAuthEvent } = loadModule();
      const { instance, loginRedirect, logoutRedirect } = makeInstance();

      handleMsalAuthEvent(instance, {
        eventType: EventType.LOGIN_FAILURE,
        interactionType: InteractionType.Redirect,
        error: new (jest.requireActual("@azure/msal-browser").InteractionRequiredAuthError)("login_required"),
      } as unknown as EventMessage);

      expect(loginRedirect).not.toHaveBeenCalled();
      expect(logoutRedirect).not.toHaveBeenCalled();
    });

    it("normal recovery (a single expired token) still works", () => {
      const { recoverAuth, isAuthRecoveryHalted } = loadModule();
      const { instance, loginRedirect } = makeInstance();

      recoverAuth(instance);

      expect(loginRedirect).toHaveBeenCalledWith(expect.objectContaining({ prompt: "none" }));
      expect(isAuthRecoveryHalted()).toBe(false);
    });

    it("does not count recoveries older than the window", () => {
      const { recordRecoveryAndCheckRate } = loadModule();
      const RECOVERY_WINDOW_MS = 2 * 60 * 1000;
      const MAX_RECOVERIES_IN_WINDOW = 5;
      for (let i = 0; i < MAX_RECOVERIES_IN_WINDOW; i++) {
        expect(recordRecoveryAndCheckRate(1_000 + i)).toBe(false);
      }
      expect(recordRecoveryAndCheckRate(1_000 + RECOVERY_WINDOW_MS + 10)).toBe(false);
    });

    it("pins the window boundary: an entry exactly one window old is dropped, one ms younger still counts", () => {
      const RECOVERY_WINDOW_MS = 2 * 60 * 1000;
      const MAX_RECOVERIES_IN_WINDOW = 5;
      const fill = () => {
        const { recordRecoveryAndCheckRate } = loadModule();
        for (let i = 0; i < MAX_RECOVERIES_IN_WINDOW; i++) {
          expect(recordRecoveryAndCheckRate(1_000)).toBe(false);
        }
        return recordRecoveryAndCheckRate;
      };

      // 1 ms inside the window: the five old entries still count, so the sixth recovery trips.
      expect(fill()(1_000 + RECOVERY_WINDOW_MS - 1)).toBe(true);

      // Exactly one window old: the old entries are dropped, so this is recovery #1.
      sessionStorage.clear();
      expect(fill()(1_000 + RECOVERY_WINDOW_MS)).toBe(false);
    });

    it("fails open and logs errors when sessionStorage throws: the guard cannot trip, recovery still proceeds", () => {
      const errorSpy = jest.spyOn(console, "error").mockImplementation(() => {});
      const denied = () => {
        throw new Error("denied");
      };
      // setupTests.ts installs a plain (non-configurable) sessionStorage mock, so spy on its methods.
      const spies = ["getItem", "setItem", "removeItem"].map((method) =>
        jest.spyOn(window.sessionStorage, method as "getItem").mockImplementation(denied)
      );
      try {
        const { recordRecoveryAndCheckRate, recoverAuth, isAuthRecoveryHalted } = loadModule();
        for (let i = 0; i < 10; i++) {
          expect(recordRecoveryAndCheckRate(1_000 + i)).toBe(false);
        }
        expect(errorSpy).toHaveBeenCalledWith(expect.stringContaining("rate log could not be read"), expect.anything());
        expect(errorSpy).toHaveBeenCalledWith(expect.stringContaining("rate log could not be written"), expect.anything());

        const { instance, loginRedirect } = makeInstance();
        recoverAuth(instance);
        expect(loginRedirect).toHaveBeenCalledTimes(1);
        expect(isAuthRecoveryHalted()).toBe(false);
      } finally {
        spies.forEach((spy) => spy.mockRestore());
        errorSpy.mockRestore();
      }
    });

    it("resetAuthRecoveryHalt re-arms recovery", () => {
      sessionStorage.setItem("auth.recovery.halted", "1");
      const { resetAuthRecoveryHalt, isAuthRecoveryHalted, recoverAuth } = loadModule();
      const { instance, loginRedirect } = makeInstance();
      expect(isAuthRecoveryHalted()).toBe(true);

      resetAuthRecoveryHalt();
      recoverAuth(instance);

      expect(isAuthRecoveryHalted()).toBe(false);
      expect(loginRedirect).toHaveBeenCalledTimes(1);
    });
  });
});
