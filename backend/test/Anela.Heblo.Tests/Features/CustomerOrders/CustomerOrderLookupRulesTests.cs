using Anela.Heblo.Application.Features.CustomerOrders;
using FluentAssertions;

namespace Anela.Heblo.Tests.Features.CustomerOrders;

public class CustomerOrderLookupRulesTests
{
    [Theory]
    [InlineData("jana@example.cz")]
    [InlineData("jana+eshop@example.cz")]
    [InlineData("jan.novak@seznam.cz")]
    [InlineData("o'brien@mail.co.uk")]
    [InlineData("user_1@sub.anela-kosmetika.cz")]
    [InlineData("a@xn--eby-7oa.cz")]
    [InlineData("a@b.xn--p1ai")]
    public void ValidEmails_AreAccepted(string email) =>
        CustomerOrderLookupRules.IsValidEmail(CustomerOrderLookupRules.NormalizeEmail(email)!).Should().BeTrue();

    [Theory]
    // Wildcards, lists and partial values.
    [InlineData("jana*@example.cz")]
    [InlineData("%@example.cz")]
    [InlineData("jana?@example.cz")]
    [InlineData("jana@example.cz, petr@example.cz")]
    [InlineData("jana@example.cz;petr@example.cz")]
    [InlineData("jana@")]
    [InlineData("@example.cz")]
    [InlineData("example.cz")]
    [InlineData("jana@example")]
    [InlineData("<a@b.cz>")]
    // Tester's ANE-15 BUG 2 cases.
    [InlineData("a@b..cz")]
    [InlineData(".@b.cz")]
    [InlineData(".a@b.cz")]
    [InlineData("a.@b.cz")]
    [InlineData("a..b@c.cz")]
    [InlineData("a@b.cz/")]
    [InlineData("a@b.cz#")]
    [InlineData("a@b.c")]
    [InlineData("a@b.cz&statusId=-4")]
    [InlineData("a=b@c.cz")]
    [InlineData("ａ@b.cz")]
    [InlineData("a​@b.cz")]
    [InlineData("a@-b.cz")]
    [InlineData("a@b-.cz")]
    [InlineData("a@b.cz\n")]
    [InlineData("a@b@c.cz")]
    public void MalformedEmails_AreRejected(string email) =>
        CustomerOrderLookupRules.IsValidEmail(email).Should().BeFalse();

    [Fact]
    public void OverlongLocalPart_IsRejected() =>
        CustomerOrderLookupRules.IsValidEmail(new string('a', 65) + "@b.cz").Should().BeFalse();

    [Theory]
    [InlineData("2026001234", true)]
    [InlineData("VO-123", true)]
    [InlineData("2026/001", false)]
    [InlineData("../2026001", false)]
    [InlineData("2026%2F001", false)]
    [InlineData("2026 001", false)]
    [InlineData("2026001\n", false)]
    public void OrderCodes(string code, bool valid) =>
        CustomerOrderLookupRules.IsValidOrderCode(code).Should().Be(valid);
}
