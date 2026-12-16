using Anela.Heblo.Application.Features.MeetingTasks.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Adapters.Plaud.Tests;

public sealed class PlaudCliClientDiagnosticsTests
{
    private const string Id1 = "3465d31a29dce3a3819a7d164f86b12c";
    private const string SecretName = "Highly Confidential Board Meeting";

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, string Args)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var args = state is IEnumerable<KeyValuePair<string, object?>> kvs
                ? string.Join("|", kvs.Select(kv => $"{kv.Key}={kv.Value}"))
                : string.Empty;
            Entries.Add((logLevel, formatter(state, exception), args));
        }
    }

    private sealed class NoopRefresher : IPlaudTokenRefresher
    {
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task SyncToKeyVaultAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"plaud_diag_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task<string> WriteShimAsync(string dir, string body)
    {
        var path = Path.Combine(dir, "plaud.sh");
        await File.WriteAllTextAsync(path, "#!/bin/sh\n" + body);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static PlaudCliClient Create(string shim, ILogger<PlaudCliClient>? logger = null) =>
        new(logger ?? NullLogger<PlaudCliClient>.Instance,
            Options.Create(new PlaudOptions { CliExecutablePath = shim, ProcessTimeoutSeconds = 10 }),
            new NoopRefresher());

    // ── Logging (AC 2-5) ─────────────────────────────────────────────────────

    [SkippableFact]
    public async Task ListRecent_UnparseableIds_LogsInfoAndErrorWithoutNamesOrIds()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir, $"""
                if [ "$1" = "version" ]; then printf 'plaud 0.3.20\ncommit  abc1234\nbuilt   2026-12-14T02:16:32Z\n'; exit 0; fi
                printf 'Recordings in the last 7 days: 3\n\n'
                printf '  6f1c2b3a-1111-4222-8333-444455556666  {SecretName}  2026-12-10  00:42:10\n'
                printf '  6f1c2b3a-1111-4222-8333-444455556667  {SecretName}  2026-12-10  00:42:10\n'
                printf '  6f1c2b3a-1111-4222-8333-444455556668  {SecretName}  2026-12-10  00:42:10\n'
                """);
            var logger = new CapturingLogger<PlaudCliClient>();

            var result = await Create(shim, logger).ListRecentAsync(7);

            result.Should().BeEmpty();
            logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Information);
            var info = logger.Entries.Single(e => e.Level == LogLevel.Information);
            info.Message.Should().Contain("0.3.20");
            info.Args.Should().Contain("RawRowCount=3").And.Contain("ParsedCount=0")
                .And.Contain("ReportedCount=3").And.Contain("Days=7").And.Contain("ExitCode=0")
                .And.Contain("CliVersion=0.3.20").And.Contain("NoRecordingsMessage=False");

            var error = logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error).Subject;
            error.Message.Should().Contain("returned output but no recording could be parsed");
            error.Args.Should().Contain("RawRowCount=3").And.Contain("ParsedCount=0");

            foreach (var e in logger.Entries)
            {
                (e.Message + e.Args).Should().NotContain("Confidential").And.NotContain("6f1c2b3a");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task ListRecent_NoRecordingsMessage_LogsInfoOnly()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir, "printf 'No recordings in the last 7 days.\\n'\n");
            var logger = new CapturingLogger<PlaudCliClient>();

            await Create(shim, logger).ListRecentAsync(7);

            logger.Entries.Should().NotContain(e => e.Level >= LogLevel.Warning);
            logger.Entries.Single(e => e.Level == LogLevel.Information).Args
                .Should().Contain("NoRecordingsMessage=True").And.Contain("ParsedCount=0");
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task ListRecent_ValidOutput_NoWarningsOrErrors()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir,
                $"printf 'Recordings in the last 7 days: 1\\n\\n  of_{Id1}  Name  2026-12-10  00:42:10\\n'\n");
            var logger = new CapturingLogger<PlaudCliClient>();

            var result = await Create(shim, logger).ListRecentAsync(7);

            result.Should().ContainSingle();
            logger.Entries.Should().NotContain(e => e.Level >= LogLevel.Warning);
            logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Information);
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task ListRecent_PartialDropAndCountMismatch_LogWarnings()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir,
                $"printf 'Recordings in the last 7 days: 5\\n  of_{Id1}  Name  2026-12-10  1h\\n  bad  Name  2026-12-10  1h\\n'\n");
            var logger = new CapturingLogger<PlaudCliClient>();

            await Create(shim, logger).ListRecentAsync(7);

            var warnings = logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToList();
            warnings.Should().Contain(m => m.Contains("rows dropped by parser"));
            warnings.Should().Contain(m => m.Contains("does not match"));
            logger.Entries.Should().NotContain(e => e.Level == LogLevel.Error);
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task ListRecent_HeaderReportsZeroAndNoRows_IsNotAnError()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir, "printf 'Recordings in the last 7 days: 0\\n'\n");
            var logger = new CapturingLogger<PlaudCliClient>();

            await Create(shim, logger).ListRecentAsync(7);

            logger.Entries.Should().NotContain(e => e.Level >= LogLevel.Warning);
        }
        finally { Directory.Delete(dir, true); }
    }

    // ── Version ──────────────────────────────────────────────────────────────

    [SkippableFact]
    public async Task GetCliVersion_ParsesVersionCommitBuilt_AndCaches()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var calls = Path.Combine(dir, "calls.log");
            var shim = await WriteShimAsync(dir,
                $"echo \"$@\" >> \"{calls}\"\nprintf 'plaud 0.3.20\\ncommit  36a03c2\\nbuilt   2026-12-14T02:16:32Z\\n'\n");
            var client = Create(shim);

            var first = await client.GetCliVersionAsync();
            var second = await client.GetCliVersionAsync();

            first.Version.Should().Be("0.3.20");
            first.Commit.Should().Be("36a03c2");
            first.Built.Should().Be("2026-12-14T02:16:32Z");
            second.Should().BeSameAs(first);
            (await File.ReadAllLinesAsync(calls)).Should().Equal("version");
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task GetCliVersion_FallsBackToDashDashVersion()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir, """
                if [ "$1" = "--version" ]; then echo "0.2.9"; exit 0; fi
                echo "unknown command" >&2; exit 1
                """);

            var info = await Create(shim).GetCliVersionAsync();

            info.Version.Should().Be("0.2.9");
            info.Commit.Should().BeNull();
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task GetCliVersion_BothFail_ReturnsUnknownWithExitCode_AndIsNotCached()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var calls = Path.Combine(dir, "calls.log");
            var shim = await WriteShimAsync(dir, $"echo \"$@\" >> \"{calls}\"\necho boom >&2\nexit 3\n");
            var client = Create(shim);

            var info = await client.GetCliVersionAsync();
            await client.GetCliVersionAsync();

            info.Version.Should().Be("unknown");
            info.ExitCode.Should().Be(3);
            (await File.ReadAllLinesAsync(calls)).Should().HaveCount(4); // version + --version, twice
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task GetCliVersion_CliMissing_ReturnsUnknown()
    {
        var info = await Create("/nonexistent/plaud-cli").GetCliVersionAsync();

        info.Version.Should().Be("unknown");
        info.ExitCode.Should().BeNull();
    }

    // ── Lock (AC 7) ──────────────────────────────────────────────────────────

    private const string OverlapShim = """
        if [ "$1" = "version" ]; then echo "plaud 0.3.20"; exit 0; fi
        if ! mkdir "$LOCKDIR" 2>/dev/null; then echo overlap >> "$OVERLAP"; fi
        sleep 0.4
        rmdir "$LOCKDIR" 2>/dev/null
        printf 'No recordings in the last 7 days.\n'
        """;

    [SkippableFact]
    public async Task ConcurrentCalls_NeverRunTwoCliProcessesAtOnce()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var lockDir = Path.Combine(dir, "running");
            var overlap = Path.Combine(dir, "overlap.log");
            var shim = await WriteShimAsync(dir, $"LOCKDIR=\"{lockDir}\"\nOVERLAP=\"{overlap}\"\n" + OverlapShim);
            var client = Create(shim);

            await Task.WhenAll(
                client.ListRecentAsync(7),
                client.ListRecentAsync(7),
                client.RunRecentAsync(7, TimeSpan.FromSeconds(10)),
                client.RunFilesAsync(1, 50, TimeSpan.FromSeconds(10)));

            File.Exists(overlap).Should().BeFalse("CLI processes must be serialised");
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task Diagnostics_WhenLockHeld_ThrowsPlaudBusyException_AndVersionDoesNotWait()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir, """
                if [ "$1" = "version" ]; then echo "plaud 0.3.20"; exit 0; fi
                sleep 1.5
                printf 'No recordings in the last 7 days.\n'
                """);
            var client = Create(shim);

            var running = client.ListRecentAsync(7);
            await Task.Delay(300);

            var act = () => client.RunRecentAsync(7, TimeSpan.FromMilliseconds(200));
            await act.Should().ThrowAsync<PlaudBusyException>();
            var act2 = () => client.RunFilesAsync(1, 50, TimeSpan.FromMilliseconds(200));
            await act2.Should().ThrowAsync<PlaudBusyException>();

            (await client.GetCliVersionAsync()).Version.Should().Be("0.3.20");
            await running;
        }
        finally { Directory.Delete(dir, true); }
    }

    // ── Diagnostics results (AC 12) ──────────────────────────────────────────

    [SkippableFact]
    public async Task Diagnostics_RunOnlyVersionRecentFiles_WithFixedArguments()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var calls = Path.Combine(dir, "calls.log");
            var shim = await WriteShimAsync(dir,
                $"echo \"$@\" >> \"{calls}\"\nif [ \"$1\" = version ]; then echo 'plaud 0.3.20'; fi\n");
            var client = Create(shim);

            var recent = await client.RunRecentAsync(14, TimeSpan.FromSeconds(5));
            var files = await client.RunFilesAsync(1, 50, TimeSpan.FromSeconds(5));
            await client.GetCliVersionAsync();

            recent.Args.Should().Equal("recent", "--days", "14");
            files.Args.Should().Equal("files", "--page", "1", "--page-size", "50");
            (await File.ReadAllLinesAsync(calls)).Should()
                .Equal("recent --days 14", "files --page 1 --page-size 50", "version");
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task RunRecent_Success_ReturnsRowsStatsAndRedactedStderr()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir, $"""
                echo "Fetching recordings Bearer topsecret" >&2
                printf '\nRecordings in the last 14 days: 1\n\n  of_{Id1}  {SecretName}  2026-12-10  00:42:10\n'
                """);

            var result = await Create(shim).RunRecentAsync(14, TimeSpan.FromSeconds(5));

            result.ExitCode.Should().Be(0);
            result.ErrorType.Should().BeNull();
            result.Stderr.Should().Contain("Fetching").And.NotContain("topsecret");
            result.Stats.ParsedCount.Should().Be(1);
            result.Rows.Should().ContainSingle().Which.NameMasked.Should().NotContain("Confidential");
            result.DurationMs.Should().BeGreaterOrEqualTo(0);
        }
        finally { Directory.Delete(dir, true); }
    }

    [SkippableFact]
    public async Task RunRecent_CliFails_ReturnsErrorInResultInsteadOfThrowing()
    {
        Skip.If(OperatingSystem.IsWindows(), "Shim script requires bash");
        var dir = NewDir();
        try
        {
            var shim = await WriteShimAsync(dir,
                "echo '[UNSUPPORTED] not available with the identity link eyJhbGciOiJIUzI1NiJ9.eyJhIjoiYiJ9.sig' >&2\nexit 2\n");

            var result = await Create(shim).RunRecentAsync(14, TimeSpan.FromSeconds(5));

            result.ExitCode.Should().Be(2);
            result.ErrorCode.Should().Be("UNSUPPORTED");
            result.ErrorType.Should().NotBeNullOrEmpty();
            (result.ErrorMessage + result.Stderr).Should().NotContain("eyJ");
            result.Rows.Should().BeEmpty();
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task RunRecent_CliMissing_ReportsCliNotFound()
    {
        var result = await Create("/nonexistent/plaud-cli").RunRecentAsync(14, TimeSpan.FromSeconds(5));

        result.ErrorType.Should().Be("CliNotFound");
        result.ExitCode.Should().BeNull();
    }
}
