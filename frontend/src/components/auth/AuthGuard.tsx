import React, { useEffect, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useAuth } from "../../auth/useAuth";
import { useMockAuth, shouldUseMockAuth } from "../../auth/mockAuth";
import { useE2EAuth, isE2ETestMode } from "../../auth/e2eAuth";
import {
  isAuthRecoveryHalted,
  resetAuthRecoveryHalt,
  subscribeAuthRecoveryHalted,
} from "../../auth/authRecovery";

interface AuthGuardProps {
  children: React.ReactNode;
}

const AuthGuard: React.FC<AuthGuardProps> = ({ children }) => {
  const navigate = useNavigate();

  // Priority: E2E auth > Mock auth > Real auth
  const realAuth = useAuth();
  const mockAuth = useMockAuth();
  const e2eAuth = useE2EAuth();

  // Choose authentication method based on context
  const auth = isE2ETestMode()
    ? e2eAuth
    : shouldUseMockAuth()
      ? mockAuth
      : realAuth;
  const { isAuthenticated, inProgress, login } = auth;

  // The auth-recovery reload-rate guard tripped: stop all automatic redirects and wait
  // for the user to sign in explicitly.
  const [recoveryHalted, setRecoveryHalted] = useState(isAuthRecoveryHalted());
  useEffect(() => {
    setRecoveryHalted(isAuthRecoveryHalted());
    return subscribeAuthRecoveryHalted(() => setRecoveryHalted(isAuthRecoveryHalted()));
  }, []);

  useEffect(() => {
    if (!isAuthenticated && inProgress === "none" && !recoveryHalted) {
      // Preserve the current path so the user lands back here after the login redirect.
      // App.tsx clears auth.returnUrl on non-redirect page loads, so this runs after
      // that cleanup and is preserved through the Azure AD redirect cycle.
      const currentPath = window.location.pathname + window.location.search;
      if (currentPath && currentPath !== "/") {
        localStorage.setItem("auth.returnUrl", currentPath);
      }
      login().catch((error) => {
        console.error("Authentication failed:", error);
      });
    }
  }, [isAuthenticated, inProgress, login, recoveryHalted]);

  useEffect(() => {
    if (isAuthenticated && inProgress === "none") {
      const returnUrl = localStorage.getItem("auth.returnUrl");
      if (returnUrl) {
        // Consume the stored returnUrl once authenticated. Removing it even when it
        // already matches the current path is important: otherwise a deep-linked load
        // (e.g. /terminal/lot-identification) leaves a stale returnUrl that yanks the
        // user back here on their first in-app navigation. Navigate only when it differs.
        localStorage.removeItem("auth.returnUrl");
        if (returnUrl !== window.location.pathname) {
          navigate(returnUrl);
        }
      }
    }
  }, [isAuthenticated, inProgress, navigate]);

  if (recoveryHalted) {
    const handleSignIn = () => {
      resetAuthRecoveryHalt();
      // Unauthenticated users are signed in by the auto-login effect once the halt is
      // cleared; a user with a stale (rejected) account needs an explicit login.
      if (isAuthenticated) {
        login().catch((error) => {
          console.error("Authentication failed:", error);
        });
      }
    };
    return (
      <div
        className="min-h-screen flex items-center justify-center bg-gray-50 dark:bg-graphite-surface-2"
        data-testid="auth-recovery-halted"
      >
        <div className="text-center max-w-sm mx-4">
          <h1 className="text-xl font-semibold text-gray-900 dark:text-graphite-text mb-2">
            Přihlášení vypršelo
          </h1>
          <p className="text-gray-600 dark:text-graphite-muted mb-6">
            Automatické obnovení přihlášení se nezdařilo. Přihlaste se prosím znovu.
          </p>
          <button
            onClick={handleSignIn}
            className="px-4 py-2 bg-indigo-600 text-white rounded-md hover:bg-indigo-700 transition-colors"
          >
            Přihlásit se
          </button>
        </div>
      </div>
    );
  }

  // Show loading while authentication is in progress
  if (inProgress !== "none") {
    return (
      <div className="min-h-screen flex items-center justify-center bg-gray-50 dark:bg-graphite-surface-2">
        <div className="text-center">
          <div className="inline-block animate-spin rounded-full h-8 w-8 border-b-2 border-indigo-600 mb-4"></div>
          <p className="text-gray-600 dark:text-graphite-muted">Přihlašování...</p>
        </div>
      </div>
    );
  }

  // Show loading while waiting for authentication check
  if (!isAuthenticated) {
    return (
      <div className="min-h-screen flex items-center justify-center bg-gray-50 dark:bg-graphite-surface-2">
        <div className="text-center">
          <div className="inline-block animate-spin rounded-full h-8 w-8 border-b-2 border-indigo-600 mb-4"></div>
          <p className="text-gray-600 dark:text-graphite-muted">Kontrola přihlášení...</p>
        </div>
      </div>
    );
  }

  // User is authenticated, render the protected content
  return <>{children}</>;
};

export default AuthGuard;
