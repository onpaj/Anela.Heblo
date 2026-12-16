using Anela.Heblo.Application.Features.MeetingTasks.Services;
using FluentAssertions;

namespace Anela.Heblo.Adapters.Plaud.Tests;

public sealed class PlaudOutputRedactorTests
{
    private const string FakeJwt =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";

    [Fact]
    public void Redact_RemovesJwtBearerAndTokenValues()
    {
        var stderr = $"failed: {FakeJwt} header Authorization: Bearer abc123secret "
                     + "{\"refresh_token\":\"my-refresh-value\",\"access_token\": \"my-access-value\"} "
                     + "refresh_token=plainvalue";

        var result = PlaudOutputRedactor.Redact(stderr, 2000);

        result.Should().NotContain(FakeJwt);
        result.Should().NotContain("eyJ");
        result.Should().NotContain("abc123secret");
        result.Should().NotContain("my-refresh-value");
        result.Should().NotContain("my-access-value");
        result.Should().NotContain("plainvalue");
        result.Should().Contain("failed:");
    }

    [Fact]
    public void Redact_RemovesLongBase64AndHexRuns_ButKeepsShortIds()
    {
        var longHex = new string('a', 64);
        var longB64 = "QUJDREVGR0hJSktMTU5PUFFSU1RVVldYWVphYmNkZWZnaGlqa2xtbm9wcQ==";
        var id = "of_61d13e01aaaaaaaaaaaaaaaaaaaaaaaa"; // 35 chars

        var result = PlaudOutputRedactor.Redact($"{longHex} {longB64} {id}", 2000);

        result.Should().NotContain(longHex);
        result.Should().NotContain(longB64);
        result.Should().Contain(id);
    }

    [Fact]
    public void Redact_TruncatesToMaxLength_AndHandlesNull()
    {
        PlaudOutputRedactor.Redact(new string('x', 5000).Replace("x", "ab "), 2000).Length.Should().Be(2000);
        PlaudOutputRedactor.Redact(null, 2000).Should().BeEmpty();
    }

    [Fact]
    public void MaskName_UsesLengthAndSha256Prefix()
    {
        // SHA-256("abc") = ba7816bf...
        PlaudOutputRedactor.MaskName("abc").Should().Be("name(len=3)#ba7816");
    }
}
