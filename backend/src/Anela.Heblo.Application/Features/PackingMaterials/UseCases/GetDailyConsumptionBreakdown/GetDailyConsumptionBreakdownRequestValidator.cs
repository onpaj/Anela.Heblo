using System.Globalization;
using FluentValidation;

namespace Anela.Heblo.Application.Features.PackingMaterials.UseCases.GetDailyConsumptionBreakdown;

public class GetDailyConsumptionBreakdownRequestValidator : AbstractValidator<GetDailyConsumptionBreakdownRequest>
{
    public GetDailyConsumptionBreakdownRequestValidator()
    {
        RuleFor(x => x.Date)
            .Must(BeValidDate).WithMessage("Date must be in yyyy-MM-dd format.");
    }

    private static bool BeValidDate(string? value)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
