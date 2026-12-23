# Version fallback reads entry assembly (#4423)

**Goal:** `GetConfigurationHandler.GetVersionFromSources()` fallback must read the version from the API entry-point assembly instead of the Application assembly.

- [x] Replace `Assembly.GetExecutingAssembly()` with `Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly()` in the fallback (APP_VERSION keeps priority).
- [x] Tests: existing tests unchanged. Under the test host the entry assembly is the test host, so a unit test cannot reliably distinguish entry from executing assembly without an IOptions/abstraction refactor (explicitly out of scope).
- [x] Validate: `dotnet build`, `dotnet format --verify-no-changes`, `dotnet test --filter GetConfigurationHandlerTests`.
