using Anela.Heblo.Application.Features.MeetingTasks.Services;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Adapters.Plaud.Tests;

public sealed class PlaudCliClientRunTests
{
    // ── Fake refresh client ──────────────────────────────────────────────────

    private sealed class FakeRefreshClient : IPlaudTokenRefreshClient
    {
        private readonly Func<string, Task<PlaudTokens>> _handler;

        public int CallCount { get; private set; }
        public string? CapturedRefreshToken { get; private set; }

        private FakeRefreshClient(Func<string, Task<PlaudTokens>> handler) => _handler = handler;

        public static FakeRefreshClient Succeeds(PlaudTokens tokens) =>
            new(_ => Task.FromResult(tokens));

        public static FakeRefreshClient Throws(Exception ex) =>
            new(_ => Task.FromException<PlaudTokens>(ex));

        public async Task<PlaudTokens> RefreshAsync(string refreshToken, CancellationToken ct = default)
        {
            CapturedRefreshToken = refreshToken;
            CallCount++;
            return await _handler(refreshToken);
        }
    }

    // ── Fake token refresher ────────────────────────────────────────────────

    private sealed class FakeTokenRefresher : IPlaudTokenRefresher
    {
        public int RefreshCallCount { get; private set; }
        public int SyncCallCount { get; private set; }

        public Task RefreshAsync(CancellationToken ct = default)
        {
            RefreshCallCount++;
            throw new InvalidOperationException("should not be called");
        }

        public Task SyncToKeyVaultAsync(CancellationToken ct = default)
        {
            SyncCallCount++;
            return Task.CompletedTask;
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    // Far-future Unix millisecond expiry so the refresher's past-check passes.
    private static readonly long FutureExpiresAt =
        DateTimeOffset.UtcNow.AddDays(14).ToUnixTimeMilliseconds();

    private static PlaudOptions OptionsFor(string shimPath) => new()
    {
        CliExecutablePath = shimPath,
        ProcessTimeoutSeconds = 10
    };

    private static (string dir, string shimPath, string tokensPath) CreateTestDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"plaud_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return (dir, Path.Combine(dir, "plaud.sh"), Path.Combine(dir, "tokens.json"));
    }

    private static PlaudCliClient CreateClient(string shimPath, IPlaudTokenRefreshClient refreshClient, string tokensPath)
    {
        var refresher = new PlaudTokenRefresher(
            refreshClient,
            NullLogger<PlaudTokenRefresher>.Instance,
            secretClient: null,
            tokensFilePath: tokensPath);

        return new PlaudCliClient(
            NullLogger<PlaudCliClient>.Instance,
            Options.Create(OptionsFor(shimPath)),
            refresher);
    }

    private static async Task WriteTokensAsync(string path, string accessToken = "old-token",
        string refreshToken = "refresh-token")
    {
        var tokens = new PlaudTokens(accessToken, refreshToken, FutureExpiresAt, "Bearer");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(tokens));
    }

    // ── Recording id is passed to the CLI unchanged for prefixed ids ─────

    [SkippableTheory]
    [InlineData("f_61d13e01b52688976a6e0b6f6d952888", "f_61d13e01b52688976a6e0b6f6d952888")]
    [InlineData("61d13e01b52688976a6e0b6f6d952888", "of_61d13e01b52688976a6e0b6f6d952888")]
    public async Task RecordingCalls_PassExpectedIdToCli(string storedId, string expectedCliId)
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");

        var (dir, shimPath, tokensPath) = CreateTestDir();
        try
        {
            var argsFile = Path.Combine(dir, "args.log");
            await File.WriteAllTextAsync(shimPath, $"#!/bin/sh\necho \"$@\" >> \"{argsFile}\"\nexit 0\n");
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await WriteTokensAsync(tokensPath);
            var client = CreateClient(shimPath, FakeRefreshClient.Succeeds(
                new PlaudTokens("a", "b", FutureExpiresAt, "Bearer")), tokensPath);

            await client.GetFileDetailAsync(storedId);
            await client.GetTranscriptAsync(storedId);
            await client.GetSummaryAsync(storedId);

            var lines = await File.ReadAllLinesAsync(argsFile);
            lines.Should().HaveCount(3);
            lines[0].Should().Be($"file {expectedCliId}");
            lines[1].Should().StartWith($"transcript {expectedCliId} -o ");
            lines[2].Should().StartWith($"summary {expectedCliId} -o ");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Auth-failed: retry succeeds after refresh ─────────────────────────

    [SkippableFact]
    public async Task RunCli_WhenAuthFails_RefreshesTokenAndRetries_ReturnsOutput()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var (dir, shimPath, tokensPath) = CreateTestDir();
        try
        {
            // Shim succeeds only after the tokens file contains the refreshed access token.
            await File.WriteAllTextAsync(shimPath,
                $"""
                #!/bin/sh
                TFILE="{tokensPath}"
                if grep -q '"refreshed-token"' "$TFILE" 2>/dev/null; then
                    printf "Recordings in the last 7 days: 0\n"
                    exit 0
                else
                    printf '[AUTH_FAILED] Token invalid or expired\n' >&2
                    exit 1
                fi
                """);
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            await WriteTokensAsync(tokensPath);

            var refreshed = new PlaudTokens("refreshed-token", "new-refresh", FutureExpiresAt, "Bearer");
            var refreshClient = FakeRefreshClient.Succeeds(refreshed);
            var client = CreateClient(shimPath, refreshClient, tokensPath);

            var result = await client.ListRecentAsync(7);

            result.Should().BeEmpty();
            refreshClient.CallCount.Should().Be(1);
            refreshClient.CapturedRefreshToken.Should().Be("refresh-token");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Auth-failed: refresh HTTP call throws ─────────────────────────────

    [SkippableFact]
    public async Task RunCli_WhenAuthFailsAndRefreshThrows_ThrowsPlaudAuthExpiredException()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var (dir, shimPath, tokensPath) = CreateTestDir();
        try
        {
            await File.WriteAllTextAsync(shimPath,
                "#!/bin/sh\nprintf '[AUTH_FAILED] Token invalid or expired\\n' >&2\nexit 1\n");
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            await WriteTokensAsync(tokensPath);

            var expectedInner = new HttpRequestException("Plaud token refresh failed: 401 Unauthorized");
            var refreshClient = FakeRefreshClient.Throws(expectedInner);
            var client = CreateClient(shimPath, refreshClient, tokensPath);

            Func<Task> act = () => client.ListRecentAsync(7);

            var thrown = await act.Should().ThrowAsync<PlaudAuthExpiredException>();
            thrown.Which.InnerException.Should().BeSameAs(expectedInner);
            thrown.Which.Message.Should().Contain("token refresh failed");
            refreshClient.CallCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Auth-failed: retry also fails ─────────────────────────────────────

    [SkippableFact]
    public async Task RunCli_WhenAuthFailsAndRetryAlsoFails_ThrowsPlaudAuthExpiredException()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var (dir, shimPath, tokensPath) = CreateTestDir();
        try
        {
            // Shim always fails with AUTH_FAILED, regardless of tokens. Also records one line per
            // invocation to countFile so the test can assert the CLI is invoked exactly twice
            // (initial call + one retry) with no runaway retry loop.
            var countFile = Path.Combine(dir, "invocations.log");
            await File.WriteAllTextAsync(shimPath,
                $"#!/bin/sh\necho invoked >> \"{countFile}\"\nprintf '[AUTH_FAILED] Token invalid or expired\\n' >&2\nexit 1\n");
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            await WriteTokensAsync(tokensPath);

            var refreshed = new PlaudTokens("refreshed-token", "new-refresh", FutureExpiresAt, "Bearer");
            var refreshClient = FakeRefreshClient.Succeeds(refreshed);
            var client = CreateClient(shimPath, refreshClient, tokensPath);

            Func<Task> act = () => client.ListRecentAsync(7);

            await act.Should().ThrowAsync<PlaudAuthExpiredException>();
            refreshClient.CallCount.Should().Be(1);

            var invocationLines = await File.ReadAllLinesAsync(countFile);
            invocationLines.Should().HaveCount(2);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Auth-failed: tokens file missing ─────────────────────────────────

    [SkippableFact]
    public async Task RunCli_WhenAuthFailsAndTokensFileMissing_ThrowsPlaudAuthExpiredException()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var (dir, shimPath, tokensPath) = CreateTestDir();
        try
        {
            await File.WriteAllTextAsync(shimPath,
                "#!/bin/sh\nprintf '[AUTH_FAILED] Token invalid or expired\\n' >&2\nexit 1\n");
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            // Intentionally do NOT write tokens file.
            var refreshClient = FakeRefreshClient.Succeeds(
                new PlaudTokens("t", "r", FutureExpiresAt, "Bearer"));
            var client = CreateClient(shimPath, refreshClient, tokensPath);

            Func<Task> act = () => client.ListRecentAsync(7);

            await act.Should().ThrowAsync<PlaudAuthExpiredException>();
            refreshClient.CallCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Non-zero exit without AUTH_FAILED ────────────────────────────────

    [SkippableFact]
    public async Task RunCli_WhenCliExitsNonZeroWithoutAuthFailed_ThrowsInvalidOperationException()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var (dir, shimPath, tokensPath) = CreateTestDir();
        try
        {
            await File.WriteAllTextAsync(shimPath,
                "#!/bin/sh\nprintf 'some other error\\n' >&2\nexit 1\n");
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var refreshClient = FakeRefreshClient.Succeeds(
                new PlaudTokens("t", "r", FutureExpiresAt, "Bearer"));
            var client = CreateClient(shimPath, refreshClient, tokensPath);

            Func<Task> act = () => client.ListRecentAsync(7);

            await act.Should()
                .ThrowAsync<InvalidOperationException>()
                .WithMessage("*some other error*");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Upstream 5xx ─────────────────────────────────────────────────────

    private static async Task<(PlaudCliClient client, string dir, FakeTokenRefresherCounting refresher)> CreateShimClientAsync(string stderrText)
    {
        var (dir, shimPath, _) = CreateTestDir();
        var errFile = Path.Combine(dir, "err.txt");
        await File.WriteAllTextAsync(errFile, stderrText);
        await File.WriteAllTextAsync(shimPath, $"#!/bin/sh\ncat \"{errFile}\" >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var refresher = new FakeTokenRefresherCounting();
        var client = new PlaudCliClient(
            NullLogger<PlaudCliClient>.Instance,
            Options.Create(OptionsFor(shimPath)),
            refresher);
        return (client, dir, refresher);
    }

    private sealed class FakeTokenRefresherCounting : IPlaudTokenRefresher
    {
        public int RefreshCallCount { get; private set; }

        public Task RefreshAsync(CancellationToken ct = default)
        {
            RefreshCallCount++;
            return Task.CompletedTask;
        }

        public Task SyncToKeyVaultAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    [SkippableFact]
    public async Task RunCli_WhenUpstreamReturns500_ThrowsPlaudUpstreamUnavailableExceptionWithoutRefresh()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");

        var (client, dir, refresher) = await CreateShimClientAsync(
            "- Fetching recordings from the last 7 days...\n✗ [FETCH_FAILED] Failed to fetch recent files.\nError: API error: 500 Internal Server Error\n");
        try
        {
            Func<Task> act = () => client.ListRecentAsync(7);

            var thrown = await act.Should().ThrowAsync<PlaudUpstreamUnavailableException>();
            thrown.Which.StatusCode.Should().Be(500);
            thrown.Which.Message.Should().Contain("API error: 500 Internal Server Error");
            refresher.RefreshCallCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [SkippableFact]
    public async Task RunCli_WhenCliReportsUnreachable_ThrowsPlaudUpstreamUnavailableExceptionWithoutStatusOrRefresh()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");

        var (client, dir, refresher) = await CreateShimClientAsync(
            "- Fetching recordings from the last 7 days...\n✗ [UNREACHABLE] Cannot reach Plaud servers. Check your network.\nTypeError: fetch failed | cause: ConnectTimeoutError: Connect Timeout Error (attempted addresses: 104.18.7.192:443, 104.18.6.192:443, timeout: 10000ms) (UND_ERR_CONNECT_TIMEOUT)\n");
        try
        {
            Func<Task> act = () => client.ListRecentAsync(7);

            var thrown = await act.Should().ThrowAsync<PlaudUpstreamUnavailableException>();
            thrown.Which.StatusCode.Should().BeNull();
            thrown.Which.Message.Should().Contain("[UNREACHABLE]");
            refresher.RefreshCallCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [SkippableFact]
    public async Task RunCli_WhenCliReportsAuthFailed_StillThrowsPlaudAuthExpiredException()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");

        var (client, dir, _) = await CreateShimClientAsync("[AUTH_FAILED] Token invalid or expired\n");
        try
        {
            Func<Task> act = () => client.ListRecentAsync(7);

            await act.Should().ThrowAsync<PlaudAuthExpiredException>();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [SkippableFact]
    public async Task RunCli_When404_ThrowsPlainInvalidOperationException()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");

        var (client, dir, _) = await CreateShimClientAsync("Error: API error: 404 Not Found\n");
        try
        {
            Func<Task> act = () => client.ListRecentAsync(7);

            var thrown = await act.Should().ThrowAsync<InvalidOperationException>();
            thrown.Which.Should().NotBeOfType<PlaudUpstreamUnavailableException>();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Plain success path ─────────────────────────────────────────────────

    [SkippableFact]
    public async Task RunCli_WhenCliSucceeds_CallsSyncToKeyVaultAndReturnsOutput()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var (dir, shimPath, _) = CreateTestDir();
        try
        {
            await File.WriteAllTextAsync(shimPath,
                "#!/bin/sh\nprintf \"Recordings in the last 7 days: 0\\n\"\nexit 0\n");
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var fake = new FakeTokenRefresher();
            var client = new PlaudCliClient(
                NullLogger<PlaudCliClient>.Instance,
                Options.Create(OptionsFor(shimPath)),
                fake);

            var result = await client.ListRecentAsync(7);

            result.Should().BeEmpty();
            fake.SyncCallCount.Should().Be(1);
            fake.RefreshCallCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Recording-id prefixing: lookups must reach the CLI in "of_" form ─────

    private const string BareRecordingId = "61d13e01b52688976a6e0b6f6d952888";
    private const string PrefixedRecordingId = "of_" + BareRecordingId;

    /// <summary>
    /// Runs <paramref name="invoke"/> against a shim that records every argument it was handed
    /// (one per line) and satisfies the "-o &lt;file&gt;" contract the transcript/summary calls use.
    /// </summary>
    private static async Task<string[]> CaptureCliArgsAsync(Func<PlaudCliClient, Task> invoke)
    {
        // Mirrors the guard in each caller; also satisfies CA1416 for SetUnixFileMode below.
        if (OperatingSystem.IsWindows()) return Array.Empty<string>();

        var (dir, shimPath, _) = CreateTestDir();
        try
        {
            var argsFile = Path.Combine(dir, "args.log");
            await File.WriteAllTextAsync(shimPath,
                $$"""
                #!/bin/sh
                for a in "$@"; do
                    echo "$a" >> "{{argsFile}}"
                done
                prev=""
                for a in "$@"; do
                    if [ "$prev" = "-o" ]; then printf '{}' > "$a"; fi
                    prev="$a"
                done
                exit 0
                """);
            File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var client = new PlaudCliClient(
                NullLogger<PlaudCliClient>.Instance,
                Options.Create(OptionsFor(shimPath)),
                new FakeTokenRefresher());

            await invoke(client);

            return await File.ReadAllLinesAsync(argsFile);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [SkippableFact]
    public async Task GetTranscriptAsync_PassesPrefixedRecordingIdToCli()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var args = await CaptureCliArgsAsync(client => client.GetTranscriptAsync(BareRecordingId));

        args.Should().ContainInOrder("transcript", PrefixedRecordingId);
        args.Should().NotContain(BareRecordingId);
    }

    [SkippableFact]
    public async Task GetSummaryAsync_PassesPrefixedRecordingIdToCli()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var args = await CaptureCliArgsAsync(client => client.GetSummaryAsync(BareRecordingId));

        args.Should().ContainInOrder("summary", PrefixedRecordingId);
        args.Should().NotContain(BareRecordingId);
    }

    [SkippableFact]
    public async Task GetFileDetailAsync_PassesPrefixedRecordingIdToCli()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        if (OperatingSystem.IsWindows()) return;

        var args = await CaptureCliArgsAsync(client => client.GetFileDetailAsync(BareRecordingId));

        args.Should().ContainInOrder("file", PrefixedRecordingId);
        args.Should().NotContain(BareRecordingId);
    }
}
