# OpenMeteo last-known-good forecast + resilience handler (#4810)

**Goal:** the weather tile/cooling tab keeps showing the last successful forecast when Open-Meteo is down, and the HTTP client retries transient failures and fails fast via a circuit breaker.

**Decisions**
- Second memory-cache entry `OpenMeteo_Forecast_LastKnownGood`, TTL `WeatherForecastOptions.StaleCacheDurationMinutes` (default 1440, never shorter than the fresh TTL).
- `GetForecastAsync` falls back to it when the fetch throws (not on caller cancellation) and logs a warning; with no stale entry the exception propagates and the handler returns `WeatherForecastUnavailable` (unchanged).
- `AddStandardResilienceHandler` configured per `RequestTimeoutSeconds`: attempt timeout = that value, 2 retries (500 ms exponential), total timeout derived, circuit breaker (min throughput 3, 50 % ratio, 30 s break). `HttpClient.Timeout` set to infinite so the pipeline owns timeouts.

**Steps**
1. Options + client fallback (TDD: tests in `OpenMeteoWeatherForecastClientTests`).
2. Resilience handler in `HebloOpenMeteoAdapterModule` (tests in `OpenMeteoResilienceTests`: retry, breaker fail-fast).
3. Update `docs/processes/sync-weather-forecast.md` and `module-weather-forecast.md`.
4. Validate: `dotnet build`, `dotnet format`, tests.
