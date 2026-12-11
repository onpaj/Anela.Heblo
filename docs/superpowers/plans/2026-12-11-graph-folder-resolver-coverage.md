# GraphFolderResolver coverage gap (#4584)

**Goal:** Pin the behaviour of
`backend/src/Anela.Heblo.Application/Shared/Rag/OneDrive/GraphFolderResolver.cs` with unit tests.

**Scope decision (unattended run):** Per the grooming comment on #4584, a leading slash (`/foo`)
resolving to `foo` under the drive root is correct behaviour, and non-404 failures surface as a
plain `HttpRequestException` from `EnsureSuccessStatusCode()` (there is no wrapper). Test-only
change; no production code or process behaviour changes.

Note: `GetOrCreateFolderIdAsync` trims `/` before resolving, so the `lastSlash == 0` branch in
`ResolveOrCreateAsync` is unreachable through the public entry point; the leading-slash test pins
the observable result (GET for `foo`, created under the root id).

**Approach:** New test class
`backend/test/Anela.Heblo.Tests/Shared/Rag/OneDrive/GraphFolderResolverTests.cs` using a
recording `HttpMessageHandler` (route → response queue) and a real `MemoryCache`.

## Tasks

1. Existing folder — GET 200 returns its id; only one request; bearer token sent.
2. Flat name (`Docs`) — GET 404 → GET root → POST `/items/{rootId}/children` with `name=Docs`.
3. Leading slash (`/Docs`) — same calls as flat name.
4. Deep path `a/b/c` — all missing: GETs for `a/b/c`, `a/b`, `a`, root, then POSTs creating
   `a` under root, `b` under `a`, `c` under `b`; returns `c`'s id.
5. Deep path with existing parent — `a/b` exists, so `c` is created under it with no root lookup.
6. 403 / 500 on GET → `HttpRequestException` with matching `StatusCode`, no POST issued.
7. POST failure (409) → `HttpRequestException`.
8. Cache — second call for the same path issues no requests; root id cached across different
   top-level folders (one root GET for two creates).
   - Check: all tests pass.
9. Validation — `dotnet build` + `dotnet format`, run
   `dotnet test --filter "FullyQualifiedName~GraphFolderResolverTests"`.
