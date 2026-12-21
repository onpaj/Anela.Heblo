using Anela.Heblo.Domain.Features.PackingMaterials;
using Anela.Heblo.Domain.Features.PackingMaterials.Enums;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Features.PackingMaterials;

public class PackingMaterialForecastedDaysTests
{
    private static PackingMaterialLog Log(decimal oldQty, decimal newQty) =>
        new(1, DateOnly.FromDateTime(DateTime.UtcNow), oldQty, newQty, LogEntryType.Manual, null);

    [Fact]
    public void CalculateForecastedDays_ReturnsNull_WhenNoConsumptionHistory()
    {
        var material = new PackingMaterial("Box", 1m, ConsumptionType.PerOrder, 100m);

        material.CalculateForecastedDays(new List<PackingMaterialLog>()).Should().BeNull();
    }

    [Fact]
    public void CalculateForecastedDays_ReturnsNull_WhenOnlyIncreases()
    {
        var material = new PackingMaterial("Box", 1m, ConsumptionType.PerOrder, 100m);

        material.CalculateForecastedDays(new List<PackingMaterialLog> { Log(10m, 20m) }).Should().BeNull();
    }

    [Fact]
    public void CalculateForecastedDays_ReturnsZero_WhenNoStock()
    {
        var material = new PackingMaterial("Box", 1m, ConsumptionType.PerOrder, 0m);

        material.CalculateForecastedDays(new List<PackingMaterialLog>()).Should().Be(0m);
    }

    [Fact]
    public void CalculateForecastedDays_ReturnsQuantityOverAverageConsumption()
    {
        var material = new PackingMaterial("Box", 1m, ConsumptionType.PerOrder, 100m);
        var logs = new List<PackingMaterialLog> { Log(50m, 40m), Log(40m, 30m) };

        material.CalculateForecastedDays(logs).Should().Be(10m);
    }
}
