using FluentAssertions;

namespace Anela.Heblo.Adapters.Plaud.Tests;

public sealed class PlaudCliClientParserTests
{
    [Fact]
    public async Task ParseFilesOutput_WithFixture_ParsesAllRecordings()
    {
        var fixturePath = Path.Combine(
            Path.GetDirectoryName(typeof(PlaudCliClientParserTests).Assembly.Location)!,
            "Fixtures", "plaud_recent_sample.txt");

        var fixtureContent = await File.ReadAllTextAsync(fixturePath);

        var result = PlaudCliClient.ParseFilesOutput(fixtureContent);

        result.Should().HaveCount(3);

        result[0].Id.Should().Be("3465d31a29dce3a3819a7d164f86b12c");
        result[0].Name.Should().BeEmpty();
        result[0].CreatedAt.Should().Be(new DateTime(2026, 5, 10));

        result[1].Id.Should().Be("f3aca6bf803532f53e6ae53c3b0b7495");
        result[1].Name.Should().BeEmpty();
        result[1].CreatedAt.Should().Be(new DateTime(2026, 5, 9));

        result[2].Id.Should().Be("b6c774e4c9b2c55fa8159db2430726cc");
        result[2].Name.Should().Be("05-13 Weekly Team Standup");
        result[2].CreatedAt.Should().Be(new DateTime(2026, 5, 8));
    }

    [Fact]
    public void ParseFilesOutput_WithEmptyInput_ReturnsEmptyList()
    {
        PlaudCliClient.ParseFilesOutput(string.Empty).Should().BeEmpty();
    }

    [Fact]
    public void ParseFilesOutput_WithHeaderOnly_ReturnsEmptyList()
    {
        PlaudCliClient.ParseFilesOutput("Recordings in the last 7 days: 0").Should().BeEmpty();
    }

    [Fact]
    public void ParseFilesOutput_IgnoresLinesWithInvalidId()
    {
        var input = """
            Recordings in the last 7 days: 1

              not-a-valid-id  2026-05-10  1h00m
              b6c774e4c9b2c55fa8159db2430726cc  2026-05-10  1h00m
            """;

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Should().HaveCount(1);
        result[0].Id.Should().Be("b6c774e4c9b2c55fa8159db2430726cc");
    }

    [Fact]
    public async Task ParseFileDetail_WithGeneratedFixture_ReturnsIsGeneratedTrue()
    {
        var fixturePath = Path.Combine(
            Path.GetDirectoryName(typeof(PlaudCliClientParserTests).Assembly.Location)!,
            "Fixtures", "plaud_file_generated_sample.txt");

        var fixtureContent = await File.ReadAllTextAsync(fixturePath);

        var result = PlaudCliClient.ParseFileDetail(fixtureContent);

        result.TranscriptAvailable.Should().BeTrue();
        result.SummaryAvailable.Should().BeTrue();
        result.AudioAvailable.Should().BeTrue();
        result.IsGenerated.Should().BeTrue();
    }

    [Fact]
    public async Task ParseFileDetail_WithRawFixture_ReturnsIsGeneratedFalse()
    {
        var fixturePath = Path.Combine(
            Path.GetDirectoryName(typeof(PlaudCliClientParserTests).Assembly.Location)!,
            "Fixtures", "plaud_file_raw_sample.txt");

        var fixtureContent = await File.ReadAllTextAsync(fixturePath);

        var result = PlaudCliClient.ParseFileDetail(fixtureContent);

        result.TranscriptAvailable.Should().BeFalse();
        result.SummaryAvailable.Should().BeFalse();
        result.AudioAvailable.Should().BeFalse();
        result.IsGenerated.Should().BeFalse();
    }

    [Fact]
    public void ParseFileDetail_IgnoresHeaderLines()
    {
        const string input = """
            - Fetching file...
            File Details:
              audio:        available
              transcript:   available
              summary:      unavailable
            """;

        var result = PlaudCliClient.ParseFileDetail(input);

        result.AudioAvailable.Should().BeTrue();
        result.TranscriptAvailable.Should().BeTrue();
        result.SummaryAvailable.Should().BeFalse();
        result.IsGenerated.Should().BeFalse();
    }

    [Fact]
    public void ParseSummaryJson_WithValidJson_ExtractsHeadlineAndContent()
    {
        const string json = "{\"header\":{\"headline\":\"Weekly Sync\"},\"ai_content\":\"# Notes\\n- item one\"}";

        var result = PlaudCliClient.ParseSummaryJson(json);

        result.Headline.Should().Be("Weekly Sync");
        result.MarkdownContent.Should().Be("# Notes\n- item one");
    }

    [Fact]
    public void ParseSummaryJson_WithMissingHeader_ReturnsEmptyHeadline()
    {
        const string json = """{"ai_content":"body text"}""";

        var result = PlaudCliClient.ParseSummaryJson(json);

        result.Headline.Should().Be(string.Empty);
        result.MarkdownContent.Should().Be("body text");
    }

    [Fact]
    public void ParseSummaryJson_WithHeaderButNoHeadline_ReturnsEmptyHeadline()
    {
        const string json = """{"header":{},"ai_content":"body text"}""";

        var result = PlaudCliClient.ParseSummaryJson(json);

        result.Headline.Should().Be(string.Empty);
        result.MarkdownContent.Should().Be("body text");
    }

    [Fact]
    public void ParseSummaryJson_WithMissingAiContent_ReturnsEmptyContent()
    {
        const string json = """{"header":{"headline":"Title Only"}}""";

        var result = PlaudCliClient.ParseSummaryJson(json);

        result.Headline.Should().Be("Title Only");
        result.MarkdownContent.Should().Be(string.Empty);
    }

    [Fact]
    public void ParseSummaryJson_WithMalformedJson_ReturnsEmptyHeadlineAndRawContent()
    {
        const string json = "{ this is not valid json";

        var result = PlaudCliClient.ParseSummaryJson(json);

        result.Headline.Should().Be(string.Empty);
        result.MarkdownContent.Should().Be(json);
    }

    [Fact]
    public void ParseSummaryJson_WithEmptyString_ReturnsEmptyHeadlineAndEmptyContent()
    {
        var result = PlaudCliClient.ParseSummaryJson(string.Empty);

        result.Headline.Should().Be(string.Empty);
        result.MarkdownContent.Should().Be(string.Empty);
    }

    [Fact]
    public void ParseFilesOutput_WithPrefixedIds_StripsPrefixToMatchStoredIds()
    {
        // Plaud's API started returning "of_"-prefixed file ids; the CLI passes them through.
        // Stored ids must stay bare so already-ingested recordings are still recognised.
        var input = """
            Recordings in the last 7 days: 2

              of_61d13e01b52688976a6e0b6f6d952888  09-16 Team standup  2026-09-16  33m33s
              of_427aee89c1fd4eadbe7cf4bc264323bc  2026-09-16  58m01s
            """;

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Should().HaveCount(2);
        result[0].Id.Should().Be("61d13e01b52688976a6e0b6f6d952888");
        result[0].Name.Should().Be("09-16 Team standup");
        result[0].CreatedAt.Should().Be(new DateTime(2026, 9, 16));
        result[1].Id.Should().Be("427aee89c1fd4eadbe7cf4bc264323bc");
        result[1].Name.Should().BeEmpty();
    }

    [Fact]
    public void ParseFilesOutput_IgnoresPrefixedLinesWithInvalidId()
    {
        var input = """
            Recordings in the last 7 days: 1

              of_not-a-valid-id  2026-09-16  1h00m
              of_b6c774e4c9b2c55fa8159db2430726cc  2026-09-16  1h00m
            """;

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Should().HaveCount(1);
        result[0].Id.Should().Be("b6c774e4c9b2c55fa8159db2430726cc");
    }

    [Theory]
    [InlineData("61d13e01b52688976a6e0b6f6d952888", "of_61d13e01b52688976a6e0b6f6d952888")]
    [InlineData("of_61d13e01b52688976a6e0b6f6d952888", "of_61d13e01b52688976a6e0b6f6d952888")]
    [InlineData("f_61d13e01b52688976a6e0b6f6d952888", "f_61d13e01b52688976a6e0b6f6d952888")]
    public void ToCliRecordingId_PassesPrefixedIdsAsIs_AndPrefixesLegacyBareIds(string stored, string expected)
    {
        // The CLI rejects bare ids with NOT_FOUND; prefixed ids (of_, f_, ...) must be sent unchanged.
        PlaudCliClient.ToCliRecordingId(stored).Should().Be(expected);
    }

    private const string Hex1 = "61d13e01b52688976a6e0b6f6d952888";
    private const string Hex2 = "3465d31a29dce3a3819a7d164f86b12c";
    private const string Hex3 = "b6c774e4c9b2c55fa8159db2430726cc";

    [Fact]
    public void ParseFilesOutput_FPrefixedId_IsStoredInFull_WithNameAndDate()
    {
        var input = $"Recordings in the last 7 days: 1\n\n  f_{Hex1}  12-09 Team Sync  2026-12-09  1h00m\n";

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Should().ContainSingle();
        result[0].Id.Should().Be($"f_{Hex1}");
        result[0].Name.Should().Be("12-09 Team Sync");
        result[0].CreatedAt.Should().Be(new DateTime(2026, 12, 9));
    }

    [Fact]
    public void ParseFilesOutput_OfPrefixedAndBareIds_AreStoredBare()
    {
        var input = $"Recordings in the last 7 days: 2\n  of_{Hex1}  A  2026-12-08  1m\n  {Hex2}  B  2026-12-07  1m\n";

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Select(r => r.Id).Should().Equal(Hex1, Hex2);
    }

    [Fact]
    public void ParseFilesOutput_MixedPrefixes_ReturnsAllInOrder()
    {
        var input = $"Recordings in the last 7 days: 3\n  f_{Hex1}  A  2026-12-10  1m\n  of_{Hex2}  B  2026-12-08  1m\n  xyz_{Hex3}  C  2026-12-07  1m\n";

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Select(r => r.Id).Should().Equal($"f_{Hex1}", Hex2, $"xyz_{Hex3}");
    }

    [Fact]
    public void ParseFilesOutput_InvalidIds_AreSkippedWithOneWarningEach_WithoutLeakingValues()
    {
        var upper = Hex1.ToUpperInvariant();
        var input = string.Join("\n",
            "Recordings in the last 7 days: 6",
            $"  f_{Hex1[..31]}  SecretName1  2026-12-09  1m",      // wrong length
            $"  f_{upper}  SecretName2  2026-12-09  1m",            // uppercase
            $"  f_{new string('z', 32)}  SecretName3  2026-12-09  1m", // non-hex
            "  f_  SecretName4  2026-12-09  1m",                    // missing hex
            "  tooshort  2026-12-09",                               // too few tokens? (2 tokens)
            $"  f_{Hex2}  Valid  2026-12-09  1m");
        var logger = new CapturingLogger();

        var result = PlaudCliClient.ParseFilesOutput(input, logger);

        result.Should().ContainSingle().Which.Id.Should().Be($"f_{Hex2}");
        logger.Messages.Should().HaveCount(5);
        logger.Messages.Should().OnlyContain(m => m.StartsWith("Plaud recent: skipped line"));
        foreach (var forbidden in new[] { Hex1, upper, "SecretName", "2026-12-09", "zzzz" })
            logger.Messages.Should().NotContain(m => m.Contains(forbidden));
    }

    [Fact]
    public void ParseFilesOutput_LongLowercaseWordWithUnderscore_IsNotEchoedAsPrefix()
    {
        var logger = new CapturingLogger();

        PlaudCliClient.ParseFilesOutput("Recordings: 1\n  secretproject_x  2026-12-09  1m\n  secretproject_x  n  2026-12-09  1m", logger);

        logger.Messages.Should().NotBeEmpty();
        logger.Messages.Should().NotContain(m => m.Contains("secretproject"));
    }

    [Fact]
    public void ParseFilesOutput_EmptyOrHeaderOnly_LogsNoWarning()
    {
        var logger = new CapturingLogger();

        PlaudCliClient.ParseFilesOutput(string.Empty, logger);
        PlaudCliClient.ParseFilesOutput("Recordings in the last 7 days: 0", logger);

        logger.Messages.Should().BeEmpty();
    }

    private sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            logLevel.Should().Be(Microsoft.Extensions.Logging.LogLevel.Warning);
            Messages.Add(formatter(state, exception));
        }
    }

    [Theory]
    [InlineData("Error: API error: 500 Internal Server Error", 500)]
    [InlineData("Error: API error: 502 Bad Gateway", 502)]
    [InlineData("Error: API error: 503 Service Unavailable", 503)]
    [InlineData("Error: API error: 504 Gateway Timeout", 504)]
    public void TryParseUpstreamStatus_Upstream5xx_ReturnsTrueAndStatus(string stderr, int expected)
    {
        PlaudCliClient.TryParseUpstreamStatus(stderr, out var status).Should().BeTrue();
        status.Should().Be(expected);
    }

    [Theory]
    [InlineData("Error: API error: 404 Not Found")]
    [InlineData("[AUTH_FAILED] Token invalid or expired")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseUpstreamStatus_NonUpstream_ReturnsFalse(string? stderr)
    {
        PlaudCliClient.TryParseUpstreamStatus(stderr, out _).Should().BeFalse();
    }
}
