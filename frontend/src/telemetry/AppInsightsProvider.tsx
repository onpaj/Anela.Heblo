import React, { useEffect } from 'react';
import { useLocation } from 'react-router-dom';
import { AppInsightsContext } from '@microsoft/applicationinsights-react-js';
import { reactPlugin, getAppInsights, startNewTelemetryOperation } from './appInsights';

interface AppInsightsProviderProps {
  children: React.ReactNode;
}

export function AppInsightsProvider({ children }: AppInsightsProviderProps) {
  const location = useLocation();

  useEffect(() => {
    startNewTelemetryOperation(location.pathname);
    // Pass uri explicitly: without it the SDK records window.location.href,
    // including the URL fragment (e.g. #code=... / #error=... from auth redirects).
    getAppInsights()?.trackPageView({
      name: location.pathname,
      uri: location.pathname + location.search,
    });
    // Page views are intentionally keyed on pathname only (unchanged behaviour).
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [location.pathname]);

  return (
    <AppInsightsContext.Provider value={reactPlugin}>
      {children}
    </AppInsightsContext.Provider>
  );
}
