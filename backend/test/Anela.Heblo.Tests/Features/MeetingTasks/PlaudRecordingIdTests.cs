using Anela.Heblo.Domain.Features.MeetingTasks;
using FluentAssertions;

namespace Anela.Heblo.Tests.Features.MeetingTasks;

public sealed class PlaudRecordingIdTests
{
    private const string Hex = "61d13e01b52688976a6e0b6f6d952888";

    [Theory]
    [InlineData(Hex, true)]
    [InlineData("of_" + Hex, true)]
    [InlineData("f_" + Hex, true)]
    [InlineData("xyz_" + Hex, true)]
    [InlineData("f_", false)]
    [InlineData("F_" + Hex, false)]
    [InlineData("f1_" + Hex, false)]
    [InlineData("61D13E01B52688976A6E0B6F6D952888", false)]
    [InlineData("f_61d13e01b52688976a6e0b6f6d95288", false)]
    [InlineData("f_61d13e01b52688976a6e0b6f6d9528888", false)]
    [InlineData("", false)]
    public void IsValid_FollowsAcceptedShape(string id, bool expected) =>
        PlaudRecordingId.IsValid(id).Should().Be(expected);

    [Theory]
    [InlineData("of_" + Hex, Hex)]
    [InlineData(Hex, Hex)]
    [InlineData("f_" + Hex, "f_" + Hex)]
    public void ToStoredId_StripsOnlyLegacyPrefix(string raw, string expected) =>
        PlaudRecordingId.ToStoredId(raw).Should().Be(expected);

    [Theory]
    [InlineData(Hex, "of_" + Hex)]
    [InlineData("of_" + Hex, "of_" + Hex)]
    [InlineData("f_" + Hex, "f_" + Hex)]
    public void ToCliId_PrefixesOnlyBareIds(string stored, string expected) =>
        PlaudRecordingId.ToCliId(stored).Should().Be(expected);

    [Theory]
    [InlineData(Hex)]
    [InlineData("of_" + Hex)]
    [InlineData("f_" + Hex)]
    public void HexPart_ReturnsLast32Chars(string id) =>
        PlaudRecordingId.HexPart(id).Should().Be(Hex);
}
