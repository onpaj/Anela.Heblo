import React from 'react';
import { render } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { ApplicationInsights } from '@microsoft/applicationinsights-web';
import { AppInsightsProvider } from '../AppInsightsProvider';
import * as appInsightsModule from '../appInsights';

const mockTrackPageView = jest.fn();
const mockAI = { trackPageView: mockTrackPageView };

describe('AppInsightsProvider', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    jest.spyOn(appInsightsModule, 'getAppInsights').mockReturnValue(
      mockAI as unknown as ApplicationInsights,
    );
    jest.spyOn(appInsightsModule, 'startNewTelemetryOperation').mockImplementation(() => undefined);
  });

  it('records page view uri without the URL fragment', () => {
    render(
      <MemoryRouter initialEntries={['/catalog?tab=margins#code=secret&state=abc']}>
        <AppInsightsProvider>
          <div />
        </AppInsightsProvider>
      </MemoryRouter>,
    );

    expect(mockTrackPageView).toHaveBeenCalledTimes(1);
    expect(mockTrackPageView).toHaveBeenCalledWith({
      name: '/catalog',
      uri: '/catalog?tab=margins',
    });
  });

  it('records page view uri as pathname when there is no query or fragment', () => {
    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <AppInsightsProvider>
          <div />
        </AppInsightsProvider>
      </MemoryRouter>,
    );

    expect(mockTrackPageView).toHaveBeenCalledWith({
      name: '/dashboard',
      uri: '/dashboard',
    });
  });
});
