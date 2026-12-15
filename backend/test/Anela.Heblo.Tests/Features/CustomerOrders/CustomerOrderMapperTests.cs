using System.Text.Json;
using Anela.Heblo.Application.Features.CustomerOrders;
using Anela.Heblo.Application.Features.CustomerOrders.Contracts;
using FluentAssertions;

namespace Anela.Heblo.Tests.Features.CustomerOrders;

public class CustomerOrderMapperTests
{
    [Fact]
    public void KeepsMerchandiseLines_DropsShippingBillingAndDiscountLines()
    {
        var order = new CustomerOrderRecord
        {
            Code = "1",
            Lines =
            [
                new CustomerOrderLine { ItemType = "product", Name = "Krém" },
                new CustomerOrderLine { ItemType = "product-set", Name = "Sada" },
                new CustomerOrderLine { ItemType = "gift", Name = "Vzorek" },
                new CustomerOrderLine { ItemType = "service", Name = "Dárkové balení" },
                new CustomerOrderLine { ItemType = "shipping", Name = "PPL" },
                new CustomerOrderLine { ItemType = "billing", Name = "Dobírka" },
                new CustomerOrderLine { ItemType = "discount-coupon", Name = "SLEVA10" },
                new CustomerOrderLine { ItemType = null, Name = "?" },
            ],
        };

        var dto = CustomerOrderMapper.ToDto(order, []);

        dto.Items.Select(i => i.Name).Should().Equal("Krém", "Sada", "Vzorek", "Dárkové balení");
    }

    [Fact]
    public void DropsPackagesWithoutTracking()
    {
        var dto = CustomerOrderMapper.ToDto(new CustomerOrderRecord { Code = "1" },
        [
            new CustomerOrderPackage { ShipmentStatus = "requested" },
            new CustomerOrderPackage { ShipmentStatus = "created", TrackingNumber = "T1" },
        ]);

        dto.Tracking.Should().ContainSingle().Which.TrackingNumber.Should().Be("T1");
    }

    [Fact]
    public void NeverSerializesTheCustomerEmail()
    {
        var dto = CustomerOrderMapper.ToDto(new CustomerOrderRecord { Code = "1", Email = "jana@example.cz" }, []);

        JsonSerializer.Serialize(dto).Should().NotContain("jana@example.cz");
    }

    [Fact]
    public void ResponseShapeHasNoSensitiveFields()
    {
        var names = typeof(CustomerOrderDto).GetProperties().Select(p => p.Name)
            .Concat(typeof(CustomerOrderItemDto).GetProperties().Select(p => p.Name))
            .Select(n => n.ToLowerInvariant())
            .ToList();

        names.Should().NotContain(n =>
            n.Contains("email") || n.Contains("phone") || n.Contains("address") || n.Contains("note")
            || n.Contains("remark") || n.Contains("purchase") || n.Contains("margin") || n.Contains("admin")
            || n.Contains("card"));
    }
}
