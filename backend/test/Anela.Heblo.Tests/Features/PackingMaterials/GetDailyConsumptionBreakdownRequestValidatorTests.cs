using Anela.Heblo.Application.Features.PackingMaterials.UseCases.GetDailyConsumptionBreakdown;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Features.PackingMaterials;

public class GetDailyConsumptionBreakdownRequestValidatorTests
{
    private readonly GetDailyConsumptionBreakdownRequestValidator _validator = new();

    [Fact]
    public void Validate_WellFormedDate_IsValid()
    {
        var result = _validator.Validate(new GetDailyConsumptionBreakdownRequest { Date = "2025-06-15" });
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("15-06-2025")]
    [InlineData("2025-13-01")]
    [InlineData("not-a-date")]
    public void Validate_MalformedDate_IsInvalid(string date)
    {
        var result = _validator.Validate(new GetDailyConsumptionBreakdownRequest { Date = date });
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(GetDailyConsumptionBreakdownRequest.Date));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingDate_IsInvalid(string? date)
    {
        var result = _validator.Validate(new GetDailyConsumptionBreakdownRequest { Date = date });
        result.IsValid.Should().BeFalse();
    }
}
