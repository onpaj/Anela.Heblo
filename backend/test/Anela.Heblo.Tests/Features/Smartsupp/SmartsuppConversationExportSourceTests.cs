using Anela.Heblo.Application.Features.Smartsupp.Infrastructure;
using Anela.Heblo.Domain.Features.Smartsupp;
using FluentAssertions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.Smartsupp;

public class SmartsuppConversationExportSourceTests
{
    private readonly Mock<ISmartsuppRepository> _repo = new();

    private SmartsuppConversationExportSource Sut() => new(_repo.Object);

    private static SmartsuppMessage Msg(string id, SmartsuppMessageAuthorType type, string? content, int minute) =>
        new()
        {
            Id = id,
            ConversationId = "c-1",
            AuthorType = type,
            Content = content,
            CreatedAt = new DateTime(2026, 11, 2, 10, minute, 0),
        };

    private static SmartsuppConversation Conv(params SmartsuppMessage[] messages) =>
        new()
        {
            Id = "c-1",
            ContactName = "Jana Nováková",
            ContactEmail = "jana@example.cz",
            LastMessageAt = new DateTime(2026, 11, 2, 11, 0, 0),
            CreatedAt = new DateTime(2026, 11, 1),
            Messages = messages.ToList(),
        };

    [Fact]
    public async Task BuildTranscriptAsync_StartsWithHeaderContainingConversationId()
    {
        _repo.Setup(r => r.GetConversationAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync(Conv(
            Msg("m1", SmartsuppMessageAuthorType.Visitor, "Kdy dorazí zásilka?", 0),
            Msg("m2", SmartsuppMessageAuthorType.Agent, "Zítra.", 1)));

        var result = await Sut().BuildTranscriptAsync("c-1", CancellationToken.None);

        var lines = result!.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        lines[0].Should().Be("Konverzace Smartsupp c-1 (2026-11-02)");
        lines[1].Should().Be("Zákazník: Kdy dorazí zásilka?");
        lines[2].Should().Be("Agent: Zítra.");
    }

    [Fact]
    public async Task BuildTranscriptAsync_DoesNotContainContactNameOrEmail()
    {
        _repo.Setup(r => r.GetConversationAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync(Conv(
            Msg("m1", SmartsuppMessageAuthorType.Visitor, "Dobrý den", 0)));

        var result = await Sut().BuildTranscriptAsync("c-1", CancellationToken.None);

        result.Should().NotContain("Jana Nováková").And.NotContain("jana@example.cz");
    }

    [Fact]
    public async Task BuildTranscriptAsync_MasksEmailAndPhoneTypedInMessages()
    {
        _repo.Setup(r => r.GetConversationAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync(Conv(
            Msg("m1", SmartsuppMessageAuthorType.Visitor, "Pište na petra.novak@seznam.cz nebo volejte +420 777 123 456", 0),
            Msg("m2", SmartsuppMessageAuthorType.Agent, "Zavolám na 602123456, cena je 1 290 Kč, objednávka 2024001234", 1)));

        var result = await Sut().BuildTranscriptAsync("c-1", CancellationToken.None);

        result.Should().NotContain("petra.novak@seznam.cz")
            .And.NotContain("777 123 456")
            .And.NotContain("602123456")
            .And.Contain("[e-mail]")
            .And.Contain("[telefon]")
            .And.Contain("1 290 Kč")
            .And.Contain("2024001234");
    }

    [Fact]
    public async Task BuildTranscriptAsync_MasksPhonesWithDashesDotsAndOtherGroupings()
    {
        _repo.Setup(r => r.GetConversationAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync(Conv(
            Msg("m1", SmartsuppMessageAuthorType.Visitor, "Tel. 777-123-456, manžel 604.12.34.56, práce 00421 905 12 34 56", 0),
            Msg("m2", SmartsuppMessageAuthorType.Agent, "Odesláno 11.12.2026, sledovací číslo 1 234 567 890, cena 1 290 Kč", 1)));

        var result = await Sut().BuildTranscriptAsync("c-1", CancellationToken.None);

        result.Should().NotContain("777-123-456")
            .And.NotContain("604.12.34.56")
            .And.NotContain("905 12 34 56")
            .And.Contain("11.12.2026")
            .And.Contain("1 234 567 890")
            .And.Contain("1 290 Kč");
    }

    [Fact]
    public async Task BuildTranscriptAsync_ReturnsNull_WhenNoTextMessages()
    {
        _repo.Setup(r => r.GetConversationAsync("c-1", It.IsAny<CancellationToken>())).ReturnsAsync(Conv(
            Msg("m1", SmartsuppMessageAuthorType.Visitor, "  ", 0)));

        var result = await Sut().BuildTranscriptAsync("c-1", CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task BuildTranscriptAsync_ReturnsNull_WhenConversationUnknown()
    {
        _repo.Setup(r => r.GetConversationAsync("nope", It.IsAny<CancellationToken>()))
            .ReturnsAsync((SmartsuppConversation?)null);

        var result = await Sut().BuildTranscriptAsync("nope", CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task ListSettledConversationsAsync_MapsRefs()
    {
        var cutoff = new DateTime(2026, 11, 10);
        var at = new DateTime(2026, 11, 2, 11, 0, 0);
        _repo.Setup(r => r.ListSettledConversationRefsAsync(cutoff, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SettledConversationRef> { new("c-1", at) });

        var result = await Sut().ListSettledConversationsAsync(cutoff, CancellationToken.None);

        result.Should().ContainSingle();
        result[0].ConversationId.Should().Be("c-1");
        result[0].LastMessageAt.Should().Be(at);
    }
}
