using FluentAssertions;

namespace Anela.Heblo.Adapters.Plaud.Tests;

public sealed class PlaudCliClientParseStatsTests
{
    private const string Id1 = "3465d31a29dce3a3819a7d164f86b12c";
    private const string Id2 = "f3aca6bf803532f53e6ae53c3b0b7495";

    [Fact]
    public void ParseRecentOutput_ValidRows_StatsMatch_NoDrops()
    {
        var input = $"""

            Recordings in the last 7 days: 2

              of_{Id1}  Weekly Sync  2026-12-10  00:42:10
              of_{Id2}  2026-12-09  00:10:00
            """;

        var result = PlaudCliClient.ParseRecentOutput(input);

        result.Recordings.Should().HaveCount(2);
        result.Stats.StdoutLength.Should().Be(input.Length);
        result.Stats.NoRecordingsMessage.Should().BeFalse();
        result.Stats.ReportedCount.Should().Be(2);
        result.Stats.RawRowCount.Should().Be(2);
        result.Stats.ParsedCount.Should().Be(2);
        result.Stats.DroppedRowShapes.Should().BeEmpty();
    }

    [Fact]
    public void ParseRecentOutput_ThreeRowsWithUnrecognisedIds_ParsesNothingAndReportsShapes()
    {
        const string input = """
            Recordings in the last 7 days: 3

              6f1c2b3a-1111-4222-8333-444455556666  Secret Name One  2026-12-10  00:42:10
              ABCDEFGHIJKLMNOPQRSTUVWX  Secret Name Two  2026-12-10  00:42:10
              short  2026-12-10
            """;

        var result = PlaudCliClient.ParseRecentOutput(input);

        result.Recordings.Should().BeEmpty();
        result.Stats.RawRowCount.Should().Be(3);
        result.Stats.ParsedCount.Should().Be(0);
        result.Stats.DroppedRowShapes.Should().HaveCount(3);
        result.Stats.DroppedRowShapes[0].FirstTokenPattern.Should().Be("uuid36");
        result.Stats.DroppedRowShapes[0].FirstTokenLength.Should().Be(36);
        result.Stats.DroppedRowShapes[0].TokenCount.Should().Be(6);
        result.Stats.DroppedRowShapes[1].FirstTokenPattern.Should().Be("other(len=24, [A-Z])");
        result.Stats.DroppedRowShapes[2].TokenCount.Should().Be(2);
        result.Stats.DroppedRowShapes.Should().OnlyContain(s => !s.HasAnsi);
    }

    [Fact]
    public void ParseRecentOutput_MoreThanThreeDrops_KeepsFirstThreeShapes()
    {
        var rows = string.Join("\n", Enumerable.Range(0, 5).Select(i => $"  bad{i}  n  2026-12-10  1h"));
        var result = PlaudCliClient.ParseRecentOutput("Recordings in the last 7 days: 5\n" + rows);

        result.Stats.RawRowCount.Should().Be(5);
        result.Stats.DroppedRowShapes.Should().HaveCount(3);
    }

    [Fact]
    public void ParseRecentOutput_DroppedRowWithAnsi_SetsFlag()
    {
        const string input = "Recordings in the last 7 days: 1\n  \u001b[32mbad\u001b[0m  n  2026-12-10  1h";

        var result = PlaudCliClient.ParseRecentOutput(input);

        result.Stats.DroppedRowShapes.Should().ContainSingle().Which.HasAnsi.Should().BeTrue();
    }

    [Fact]
    public void ParseRecentOutput_NoRecordingsMessage()
    {
        var result = PlaudCliClient.ParseRecentOutput("No recordings in the last 7 days.\n");

        result.Recordings.Should().BeEmpty();
        result.Stats.NoRecordingsMessage.Should().BeTrue();
        result.Stats.ReportedCount.Should().BeNull();
        result.Stats.RawRowCount.Should().Be(0);
        result.Stats.ParsedCount.Should().Be(0);
    }

    [Fact]
    public void ParseRecentOutput_PartialDrop_CountsDifference()
    {
        var input = $"Recordings in the last 7 days: 2\n  {Id1}  n  2026-12-10  1h\n  bad  n  2026-12-10  1h";

        var result = PlaudCliClient.ParseRecentOutput(input);

        result.Stats.RawRowCount.Should().Be(2);
        result.Stats.ParsedCount.Should().Be(1);
        result.Stats.DroppedRowShapes.Should().HaveCount(1);
    }

    [Fact]
    public void ParseRecentOutput_EmptyOutput_ZeroStats()
    {
        var result = PlaudCliClient.ParseRecentOutput(string.Empty);

        result.Stats.StdoutLength.Should().Be(0);
        result.Stats.ReportedCount.Should().BeNull();
        result.Recordings.Should().BeEmpty();
    }

    // ── Diagnostics rows ─────────────────────────────────────────────────────

    [Fact]
    public void ParseDiagnosticOutput_TokensOfUnknownShape_AreNotEchoed()
    {
        var input = "\nRecordings in the last 14 days: 1\n\n  SecretWord  Private  Meeting  Notes  Confidential\n";

        var result = PlaudCliClient.ParseDiagnosticOutput(input, isFiles: false);

        var row = result.Rows.Should().ContainSingle().Subject;
        row.IdRaw.Should().BeNull();
        row.Date.Should().BeNull();
        row.Duration.Should().BeNull();
        row.NameMasked.Should().NotContain("Private");
    }

    [Fact]
    public void ParseDiagnosticRecent_StripsAnsi_ReturnsRowsWithMaskedNames()
    {
        var input = $"\nRecordings in the last 14 days: 2\n\n  \u001b[1mof_{Id1}\u001b[0m  Weekly Sync  2026-12-10  00:42:10\n  bad-id  Other  2026-12-09  00:01:00\n";

        var result = PlaudCliClient.ParseDiagnosticOutput(input, isFiles: false);

        result.Stats.ReportedCount.Should().Be(2);
        result.Stats.RawRowCount.Should().Be(2);
        result.Stats.ParsedCount.Should().Be(1);
        result.Stats.DroppedRowShapes.Should().ContainSingle();
        result.Rows.Should().HaveCount(2);

        var first = result.Rows[0];
        first.LineNo.Should().Be(4);
        first.IdRaw.Should().Be($"of_{Id1}");
        first.IdParsed.Should().Be(Id1);
        first.IdShape.Should().Be("of_+hex32");
        first.NameMasked.Should().StartWith("name(len=11)#");
        first.NameMasked.Should().NotContain("Weekly");
        first.Date.Should().Be("2026-12-10");
        first.Duration.Should().Be("00:42:10");
        first.Parsed.Should().BeTrue();

        result.Rows[1].Parsed.Should().BeFalse();
        result.Rows[1].IdParsed.Should().BeNull();
    }

    [Fact]
    public void ParseDiagnosticFiles_SkipsHeaderSeparatorAndPageLines()
    {
        var input = $"""
            Files on this page: 2
            ID                                    NAME          DATE        DURATION
            ─────────────────────────────────────────────────────────────────────────
            of_{Id1}  Weekly Sync  2026-12-10  00:42:10
            of_{Id2}  2026-12-09  00:10:00
            Page 1
            """;

        var result = PlaudCliClient.ParseDiagnosticOutput(input, isFiles: true);

        result.Stats.ReportedCount.Should().Be(2);
        result.Stats.RawRowCount.Should().Be(2);
        result.Stats.ParsedCount.Should().Be(2);
        result.Rows.Select(r => r.IdParsed).Should().Equal(Id1, Id2);
    }

    [Fact]
    public void ParseFilesOutput_Unchanged_StillSkipsFirstLineOnly()
    {
        var input = $"Recordings in the last 7 days: 1\n  of_{Id1}  Name  2026-12-10  1h";

        var result = PlaudCliClient.ParseFilesOutput(input);

        result.Should().ContainSingle().Which.Id.Should().Be(Id1);
    }
}
