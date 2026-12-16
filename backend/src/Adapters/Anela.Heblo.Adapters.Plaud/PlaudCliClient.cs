using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Anela.Heblo.Adapters.Plaud;

public sealed class PlaudCliClient : IPlaudClient, IPlaudDiagnosticsClient
{
    private readonly ILogger<PlaudCliClient> _logger;
    private readonly IOptions<PlaudOptions> _options;
    private readonly IPlaudTokenRefresher _tokenRefresher;

    /// <summary>
    /// Serialises every CLI call that may touch the token (incl. the retry after a refresh and the
    /// Key Vault sync), so two CLI processes can never rotate the refresh token at once. The client is
    /// a singleton, so this is process-wide. <c>plaud version</c> does not take it.
    /// </summary>
    private readonly SemaphoreSlim _cliLock = new(1, 1);

    private volatile PlaudCliVersionInfo? _cachedVersion;

    /// <summary>Raw outcome of the last CLI process, captured even when the call throws.</summary>
    private sealed class CliCapture
    {
        public int? ExitCode { get; set; }
        public string Stderr { get; set; } = string.Empty;
    }

    /// <summary>
    /// Prefix Plaud's API puts on file ids (e.g. "of_61d13e01..."). Stored ids are kept bare so
    /// recordings ingested before the prefix appeared stay recognisable, but the CLI only resolves
    /// the prefixed form — a bare id returns NOT_FOUND.
    /// </summary>
    private const string CliIdPrefix = "of_";

    private static readonly Regex UpstreamStatusRegex =
        new(@"API error:\s*(5\d\d)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Detects a Plaud upstream 5xx ("API error: 500 Internal Server Error") in the CLI's stderr.
    /// </summary>
    public static bool TryParseUpstreamStatus(string? stderr, out int status)
    {
        status = 0;
        if (string.IsNullOrEmpty(stderr)) return false;
        var match = UpstreamStatusRegex.Match(stderr);
        return match.Success && int.TryParse(match.Groups[1].Value, out status);
    }

    public PlaudCliClient(ILogger<PlaudCliClient> logger, IOptions<PlaudOptions> options, IPlaudTokenRefresher tokenRefresher)
    {
        _logger = logger;
        _options = options;
        _tokenRefresher = tokenRefresher;
    }

    /// <summary>Converts a stored (bare) recording id into the prefixed form the CLI requires.</summary>
    public static string ToCliRecordingId(string recordingId) =>
        recordingId.StartsWith(CliIdPrefix, StringComparison.Ordinal) ? recordingId : CliIdPrefix + recordingId;

    public async Task<List<PlaudRecordingSummary>> ListRecentAsync(int days, CancellationToken ct = default)
    {
        var args = new[] { "recent", "--days", days.ToString() };
        var capture = new CliCapture();
        var output = await RunCliAsync(args, ct, capture);
        var parsed = ParseRecentOutput(output);

        var version = await GetCliVersionAsync(ct);
        LogRecentStats(version, days, parsed.Stats, capture.ExitCode);

        return parsed.Recordings;
    }

    // Log arguments carry counts and row shapes only, never recording names or ids.
    private void LogRecentStats(PlaudCliVersionInfo version, int days, PlaudParseStats stats, int? exitCode)
    {
        _logger.LogInformation(
            "Plaud CLI recent: version {CliVersion}, days {Days}, stdoutLength {StdoutLength}, "
            + "noRecordingsMessage {NoRecordingsMessage}, reportedCount {ReportedCount}, "
            + "rawRowCount {RawRowCount}, parsedCount {ParsedCount}, exitCode {ExitCode}",
            version.Version, days, stats.StdoutLength, stats.NoRecordingsMessage, stats.ReportedCount,
            stats.RawRowCount, stats.ParsedCount, exitCode);

        var shapes = FormatShapes(stats.DroppedRowShapes);

        // A header that reports 0 with no rows is a legitimate empty list, not a parse failure.
        var legitimatelyEmpty = stats.ReportedCount == 0 && stats.RawRowCount == 0;
        if (stats.StdoutLength > 0 && !stats.NoRecordingsMessage && stats.ParsedCount == 0 && !legitimatelyEmpty)
        {
            _logger.LogError(
                "Plaud CLI returned output but no recording could be parsed: version {CliVersion}, days {Days}, "
                + "stdoutLength {StdoutLength}, reportedCount {ReportedCount}, rawRowCount {RawRowCount}, "
                + "parsedCount {ParsedCount}, exitCode {ExitCode}, droppedRowShapes {DroppedRowShapes}",
                version.Version, days, stats.StdoutLength, stats.ReportedCount, stats.RawRowCount,
                stats.ParsedCount, exitCode, shapes);
        }
        else if (stats.ParsedCount > 0 && stats.ParsedCount < stats.RawRowCount)
        {
            _logger.LogWarning(
                "Plaud CLI rows dropped by parser: version {CliVersion}, days {Days}, "
                + "reportedCount {ReportedCount}, rawRowCount {RawRowCount}, parsedCount {ParsedCount}, "
                + "droppedRowShapes {DroppedRowShapes}",
                version.Version, days, stats.ReportedCount, stats.RawRowCount, stats.ParsedCount, shapes);
        }

        if (stats.ReportedCount.HasValue && stats.ReportedCount.Value != stats.RawRowCount)
        {
            _logger.LogWarning(
                "Plaud CLI reported count {ReportedCount} does not match raw row count {RawRowCount} "
                + "(output format changed?): version {CliVersion}, days {Days}, parsedCount {ParsedCount}, "
                + "droppedRowShapes {DroppedRowShapes}",
                stats.ReportedCount, stats.RawRowCount, version.Version, days, stats.ParsedCount, shapes);
        }
    }

    private static string FormatShapes(List<PlaudDroppedRowShape> shapes) =>
        shapes.Count == 0
            ? "none"
            : string.Join("; ", shapes.Select(s =>
                $"tokens={s.TokenCount},firstTokenLength={s.FirstTokenLength},pattern={s.FirstTokenPattern},ansi={s.HasAnsi}"));

    public async Task<string> GetTranscriptAsync(string recordingId, CancellationToken ct = default)
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await RunCliAsync(new[] { "transcript", ToCliRecordingId(recordingId), "-o", tempFile }, ct);
            return await File.ReadAllTextAsync(tempFile, ct);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    public async Task<PlaudSummaryResult> GetSummaryAsync(string recordingId, CancellationToken ct = default)
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await RunCliAsync(new[] { "summary", ToCliRecordingId(recordingId), "-o", tempFile }, ct);
            var json = await File.ReadAllTextAsync(tempFile, ct);
            return ParseSummaryJson(json);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    public static PlaudSummaryResult ParseSummaryJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var headline = root.TryGetProperty("header", out var header) &&
                           header.TryGetProperty("headline", out var h)
                ? h.GetString() ?? string.Empty
                : string.Empty;

            var content = root.TryGetProperty("ai_content", out var c)
                ? c.GetString() ?? string.Empty
                : string.Empty;

            return new PlaudSummaryResult(headline, content);
        }
        catch (JsonException)
        {
            return new PlaudSummaryResult(string.Empty, json);
        }
    }

    private async Task<string> RunCliAsync(string[] args, CancellationToken ct, CliCapture? capture = null)
    {
        await _cliLock.WaitAsync(ct);
        try
        {
            return await RunCliLockedAsync(args, capture, ct);
        }
        finally
        {
            _cliLock.Release();
        }
    }

    // Caller must hold _cliLock.
    private async Task<string> RunCliLockedAsync(string[] args, CliCapture? capture, CancellationToken ct)
    {
        try
        {
            var output = await RunCliCoreAsync(args, ct, capture);
            // The CLI rotates the on-disk refresh token during a normal (non-AUTH_FAILED) call.
            // Mirror it to Key Vault so a container restart never re-seeds a stale token. Best-effort.
            await _tokenRefresher.SyncToKeyVaultAsync(ct);
            return output;
        }
        catch (PlaudAuthExpiredException)
        {
            _logger.LogWarning("Plaud auth expired; attempting token refresh and retry.");
            try
            {
                await _tokenRefresher.RefreshAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Plaud token refresh failed.");
                throw new PlaudAuthExpiredException("token refresh failed", ex);
            }

            _logger.LogInformation("Plaud token refreshed; retrying CLI call.");
            // A second AUTH_FAILED here means the refreshed token is still rejected — surface it.
            // RefreshAsync already persisted the fresh token to Key Vault, so no extra sync needed.
            return await RunCliCoreAsync(args, ct, capture);
        }
    }

    private async Task<string> RunCliCoreAsync(string[] args, CancellationToken ct, CliCapture? capture = null)
    {
        var options = _options.Value;
        var psi = new ProcessStartInfo
        {
            FileName = options.CliExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        if (capture != null)
        {
            capture.ExitCode = null;
            capture.Stderr = string.Empty;
        }

        using var process = new Process { StartInfo = psi };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(options.ProcessTimeoutSeconds));

        try
        {
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            // Declared after `using var process`, so it is disposed first and cannot fire on a disposed Process.
            using var killRegistration = cts.Token.Register(() => TryKillProcessTree(process, _logger));

            await process.WaitForExitAsync(cts.Token);

            var output = await outputTask;
            var error = await errorTask;

            if (capture != null)
            {
                capture.ExitCode = process.ExitCode;
                capture.Stderr = error ?? string.Empty;
            }

            if (process.ExitCode != 0)
            {
                var trimmed = (error ?? string.Empty).Trim();
                if (trimmed.Contains("AUTH_FAILED", StringComparison.Ordinal))
                {
                    _logger.LogError("Plaud CLI exited with code {ExitCode}: {Error}", process.ExitCode, error);
                    throw new PlaudAuthExpiredException(trimmed);
                }
                var suffix = trimmed.Length > 0 ? $": {trimmed}" : string.Empty;
                var message = $"Plaud CLI exited with code {process.ExitCode}{suffix}";
                if (TryParseUpstreamStatus(trimmed, out var upstreamStatus))
                {
                    _logger.LogWarning("Plaud CLI upstream error {Status}: {Error}", upstreamStatus, trimmed);
                    throw new PlaudUpstreamUnavailableException(upstreamStatus, message);
                }
                _logger.LogError("Plaud CLI exited with code {ExitCode}: {Error}", process.ExitCode, error);
                throw new InvalidOperationException(message);
            }

            if (!string.IsNullOrEmpty(error))
            {
                _logger.LogWarning("Plaud CLI stderr output: {Error}", error);
            }

            return output;
        }
        catch (OperationCanceledException) when (cts.Token.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Plaud CLI process exceeded {options.ProcessTimeoutSeconds} seconds timeout");
        }
    }

    /// <summary>
    /// Kills the CLI process tree. Runs from a <see cref="CancellationToken"/> callback on a timer
    /// thread, where any escaping exception terminates the whole host — so it must never throw.
    /// </summary>
    internal static void TryKillProcessTree(Process process, ILogger logger)
    {
        try
        {
            if (process.HasExited)
            {
                return;
            }

            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogDebug(ex, "Plaud CLI process already exited; nothing to kill.");
        }
        catch (Win32Exception ex)
        {
            logger.LogWarning(ex, "Failed to kill Plaud CLI process tree.");
        }
        catch (NotSupportedException ex)
        {
            logger.LogWarning(ex, "Killing Plaud CLI process tree is not supported.");
        }
        catch (Exception ex)
        {
            // Last-resort guard: this runs on a timer thread where any escape is fatal.
            logger.LogWarning(ex, "Unexpected error killing Plaud CLI process tree.");
        }
    }

    public static List<PlaudRecordingSummary> ParseFilesOutput(string output) =>
        ParseRecentOutput(output).Recordings;

    internal sealed class PlaudRecentParseResult
    {
        public List<PlaudRecordingSummary> Recordings { get; } = new();
        public PlaudParseStats Stats { get; set; } = new();
    }

    internal sealed class PlaudDiagnosticParseResult
    {
        public PlaudParseStats Stats { get; set; } = new();
        public List<PlaudOutputRow> Rows { get; } = new();
    }

    private static readonly Regex AnsiRegex =
        new(@"\u001b\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ReportedCountRegex =
        new(@"(?:Recordings in the last \d+ days?|Files on this page):\s*(\d+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UuidRegex =
        new(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PageLineRegex =
        new(@"^Page\s+\d+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const int MaxDroppedShapes = 3;
    private const int MaxStderrLength = 2000;
    private const int MaxErrorMessageLength = 1000;

    private sealed class ScannedRow
    {
        public int LineNo { get; init; }
        public string[] Tokens { get; init; } = Array.Empty<string>();
        public string? ParsedId { get; init; }
    }

    /// <summary>
    /// Parses <c>plaud recent</c> output for the ingest. No ANSI stripping here (ANSI only sets the
    /// flag on dropped-row shapes); the recording rules are unchanged: first line is the header, a row
    /// needs at least ID, DATE and DURATION and a 32-char lowercase hex id (optionally "of_"-prefixed).
    /// </summary>
    internal static PlaudRecentParseResult ParseRecentOutput(string output)
    {
        var result = new PlaudRecentParseResult();
        var (stats, rows) = Scan(output, stripAnsi: false, isFiles: false);
        result.Stats = stats;

        foreach (var row in rows.Where(r => r.ParsedId != null))
        {
            var tokens = row.Tokens;

            // Second-to-last token is the recording date (yyyy-MM-dd); last token is duration (ignored)
            DateTime.TryParse(tokens[tokens.Length - 2], out var createdAt);

            // Everything between ID and the last two tokens is the name
            var name = string.Join(" ", tokens.Skip(1).Take(tokens.Length - 3));

            result.Recordings.Add(new PlaudRecordingSummary
            {
                Id = row.ParsedId!,
                Name = name,
                CreatedAt = createdAt
            });
        }

        return result;
    }

    // Only tokens of a known, harmless shape are echoed back by the diagnostics endpoint; anything else
    // (a changed CLI format, a non-row line) is returned as null so recording text can never leak.
    private static readonly Regex DiagnosticIdRegex = new(
        @"^(?:of_)?(?:[0-9a-fA-F]{32}|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DiagnosticDateRegex = new(
        @"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DiagnosticDurationRegex = new(
        @"^(?:\d{1,3}h\d{2}m|\d{1,3}m\d{2}s|\d{1,3}[hms]|\d{1,3}(?::\d{2}){1,2})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Row-level view of <c>recent</c> / <c>files</c> output for the diagnostics endpoint (ANSI stripped).</summary>
    internal static PlaudDiagnosticParseResult ParseDiagnosticOutput(string output, bool isFiles)
    {
        var result = new PlaudDiagnosticParseResult();
        var (stats, rows) = Scan(output, stripAnsi: true, isFiles);
        result.Stats = stats;

        foreach (var row in rows)
        {
            var tokens = row.Tokens;
            var hasFields = tokens.Length >= 3;
            var name = hasFields ? string.Join(" ", tokens.Skip(1).Take(tokens.Length - 3)) : string.Empty;

            result.Rows.Add(new PlaudOutputRow
            {
                LineNo = row.LineNo,
                IdRaw = DiagnosticIdRegex.IsMatch(tokens[0]) ? tokens[0] : null,
                IdParsed = row.ParsedId,
                IdShape = DescribeToken(tokens[0]),
                NameMasked = name.Length > 0 ? PlaudOutputRedactor.MaskName(name) : null,
                Date = hasFields && DiagnosticDateRegex.IsMatch(tokens[^2]) ? tokens[^2] : null,
                Duration = hasFields && DiagnosticDurationRegex.IsMatch(tokens[^1]) ? tokens[^1] : null,
                Parsed = row.ParsedId != null
            });
        }

        return result;
    }

    private static (PlaudParseStats Stats, List<ScannedRow> Rows) Scan(string? output, bool stripAnsi, bool isFiles)
    {
        var stats = new PlaudParseStats { StdoutLength = output?.Length ?? 0 };
        var rows = new List<ScannedRow>();

        if (string.IsNullOrWhiteSpace(output))
            return (stats, rows);

        var text = stripAnsi ? AnsiRegex.Replace(output, string.Empty) : output;
        stats.NoRecordingsMessage = text.Contains("No recordings in the last", StringComparison.Ordinal);

        var countMatch = ReportedCountRegex.Match(text);
        if (countMatch.Success && int.TryParse(countMatch.Groups[1].Value, out var reported))
            stats.ReportedCount = reported;

        var rawLines = output.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        var headerSkipped = false;

        for (var i = 0; i < rawLines.Length; i++)
        {
            var rawLine = rawLines[i];
            var line = stripAnsi ? AnsiRegex.Replace(rawLine, string.Empty) : rawLine;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var tokens = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

            if (isFiles)
            {
                if (IsFilesNonDataLine(line.Trim(), tokens))
                    continue;
            }
            else if (!headerSkipped)
            {
                // First non-empty line is the summary header ("Recordings in the last N days: X"
                // or "No recordings in the last N days.").
                headerSkipped = true;
                continue;
            }

            stats.RawRowCount++;

            // Plaud returns ids prefixed with "of_"; store them bare to stay consistent with
            // recordings ingested before the prefix existed.
            var id = tokens[0].StartsWith(CliIdPrefix, StringComparison.Ordinal)
                ? tokens[0][CliIdPrefix.Length..]
                : tokens[0];

            // Need at least ID, DATE, DURATION and a 32-char lowercase hex id.
            var parsed = tokens.Length >= 3 && IsHex32(id);

            if (parsed)
            {
                stats.ParsedCount++;
            }
            else if (stats.DroppedRowShapes.Count < MaxDroppedShapes)
            {
                stats.DroppedRowShapes.Add(new PlaudDroppedRowShape
                {
                    TokenCount = tokens.Length,
                    FirstTokenLength = tokens[0].Length,
                    FirstTokenPattern = DescribeToken(tokens[0]),
                    HasAnsi = AnsiRegex.IsMatch(rawLine)
                });
            }

            rows.Add(new ScannedRow { LineNo = i + 1, Tokens = tokens, ParsedId = parsed ? id : null });
        }

        return (stats, rows);
    }

    private static bool IsFilesNonDataLine(string trimmed, string[] tokens)
    {
        if (trimmed.StartsWith("Files on this page:", StringComparison.Ordinal)) return true;
        if (tokens[0].Equals("ID", StringComparison.OrdinalIgnoreCase)) return true;
        if (trimmed.All(c => c is '─' or '-' or '+' or '|' or ' ')) return true;
        return PageLineRegex.IsMatch(trimmed);
    }

    private static bool IsHex32(string id) =>
        id.Length == 32 && id.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

    /// <summary>Char-class description of a token (never the token text).</summary>
    private static string DescribeToken(string token)
    {
        if (token.StartsWith(CliIdPrefix, StringComparison.Ordinal) && IsHex32(token[CliIdPrefix.Length..]))
            return "of_+hex32";
        if (IsHex32(token)) return "hex32";
        if (UuidRegex.IsMatch(token)) return "uuid36";

        var classes = new StringBuilder();
        if (token.Any(c => c is >= 'a' and <= 'z')) classes.Append("a-z");
        if (token.Any(c => c is >= 'A' and <= 'Z')) classes.Append("A-Z");
        if (token.Any(c => c is >= '0' and <= '9')) classes.Append("0-9");
        if (token.Contains('_')) classes.Append('_');
        if (token.Contains('-')) classes.Append('-');
        if (token.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')))
            classes.Append('?');
        return $"other(len={token.Length}, [{classes}])";
    }

    // ── Version ──────────────────────────────────────────────────────────────

    public async Task<PlaudCliVersionInfo> GetCliVersionAsync(CancellationToken ct = default)
    {
        var cached = _cachedVersion;
        if (cached != null) return cached;

        // Runs outside the CLI lock and without token refresh / Key Vault sync: the command does not
        // touch the token. Only a successfully read version is cached.
        int? lastExitCode = null;
        foreach (var args in new[] { new[] { "version" }, new[] { "--version" } })
        {
            var capture = new CliCapture();
            try
            {
                var output = await RunCliCoreAsync(args, ct, capture);
                var info = ParseVersionOutput(output);
                if (info != null)
                {
                    info.ExitCode = capture.ExitCode;
                    _cachedVersion = info;
                    return info;
                }
                lastExitCode = capture.ExitCode;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastExitCode = capture.ExitCode;
                _logger.LogDebug(ex, "Plaud CLI '{Command}' failed while reading the version.", string.Join(' ', args));
            }
        }

        return new PlaudCliVersionInfo { Version = "unknown", ExitCode = lastExitCode };
    }

    private static readonly Regex VersionLineRegex =
        new(@"^(?:plaud\s+)?v?(?<v>\d[\w.+\-]*)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    internal static PlaudCliVersionInfo? ParseVersionOutput(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;

        var lines = output.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => AnsiRegex.Replace(l, string.Empty).Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var match = VersionLineRegex.Match(lines[0]);
        if (!match.Success) return null;

        var info = new PlaudCliVersionInfo { Version = match.Groups["v"].Value };
        foreach (var line in lines.Skip(1))
        {
            var parts = line.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) continue;
            if (parts[0].Equals("commit", StringComparison.OrdinalIgnoreCase)) info.Commit = parts[1].Trim();
            else if (parts[0].Equals("built", StringComparison.OrdinalIgnoreCase)) info.Built = parts[1].Trim();
        }

        return info;
    }

    // ── Diagnostics ──────────────────────────────────────────────────────────

    public Task<PlaudDiagnosticCommandResult> RunRecentAsync(int days, TimeSpan lockTimeout, CancellationToken ct = default) =>
        RunDiagnosticAsync(new[] { "recent", "--days", days.ToString() }, isFiles: false, lockTimeout, ct);

    public Task<PlaudDiagnosticCommandResult> RunFilesAsync(int page, int pageSize, TimeSpan lockTimeout, CancellationToken ct = default) =>
        RunDiagnosticAsync(
            new[] { "files", "--page", page.ToString(), "--page-size", pageSize.ToString() },
            isFiles: true, lockTimeout, ct);

    private async Task<PlaudDiagnosticCommandResult> RunDiagnosticAsync(
        string[] args, bool isFiles, TimeSpan lockTimeout, CancellationToken ct)
    {
        if (!await _cliLock.WaitAsync(lockTimeout, ct))
        {
            throw new PlaudBusyException();
        }

        try
        {
            var capture = new CliCapture();
            var stopwatch = Stopwatch.StartNew();
            string? stdout = null;
            Exception? failure = null;

            try
            {
                stdout = await RunCliLockedAsync(args, capture, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            stopwatch.Stop();

            var result = new PlaudDiagnosticCommandResult
            {
                Args = args.ToList(),
                ExitCode = capture.ExitCode,
                DurationMs = stopwatch.ElapsedMilliseconds,
                Stderr = PlaudOutputRedactor.Redact(capture.Stderr, MaxStderrLength)
            };

            if (failure != null)
            {
                result.ErrorType = ClassifyErrorType(failure);
                result.ErrorCode = ClassifyErrorCode(failure, capture.Stderr);
                result.ErrorMessage = PlaudOutputRedactor.Redact(failure.Message, MaxErrorMessageLength);
                return result;
            }

            var parsed = ParseDiagnosticOutput(stdout ?? string.Empty, isFiles);
            result.Stats = parsed.Stats;
            result.Rows = parsed.Rows;
            return result;
        }
        finally
        {
            _cliLock.Release();
        }
    }

    private static string ClassifyErrorType(Exception ex) => ex switch
    {
        TimeoutException => "Timeout",
        Win32Exception => "CliNotFound",
        _ => ex.GetType().Name
    };

    private static readonly Regex BracketCodeRegex =
        new(@"\[([A-Z][A-Z0-9_]{2,})\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string? ClassifyErrorCode(Exception ex, string stderr)
    {
        switch (ex)
        {
            case PlaudAuthExpiredException:
                return "AUTH_FAILED";
            case PlaudUpstreamUnavailableException upstream:
                return $"UPSTREAM_{upstream.StatusCode}";
            case TimeoutException:
                return "TIMEOUT";
            case Win32Exception:
                return null;
        }

        var bracket = BracketCodeRegex.Match(stderr);
        if (bracket.Success) return bracket.Groups[1].Value;
        return stderr.Contains("UNSUPPORTED", StringComparison.Ordinal) ? "UNSUPPORTED" : null;
    }

    public async Task<PlaudFileDetail> GetFileDetailAsync(string recordingId, CancellationToken ct = default)
    {
        var output = await RunCliAsync(new[] { "file", ToCliRecordingId(recordingId) }, ct);
        return ParseFileDetail(output);
    }

    public static PlaudFileDetail ParseFileDetail(string output)
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var colonIndex = line.IndexOf(':');
            if (colonIndex < 0) continue;

            var key = line[..colonIndex].Trim();
            var value = line[(colonIndex + 1)..].Trim();

            if (!string.IsNullOrEmpty(key) && !key.StartsWith('-') && !key.StartsWith("File"))
                lookup[key] = value;
        }

        static bool IsAvailable(Dictionary<string, string> d, string k) =>
            d.TryGetValue(k, out var v) && v.Equals("available", StringComparison.OrdinalIgnoreCase);

        return new PlaudFileDetail
        {
            TranscriptAvailable = IsAvailable(lookup, "transcript"),
            SummaryAvailable = IsAvailable(lookup, "summary"),
            AudioAvailable = IsAvailable(lookup, "audio")
        };
    }
}
