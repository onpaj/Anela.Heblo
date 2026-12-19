using Anela.Heblo.Adapters.Flexi.Manufacture;
using Anela.Heblo.Adapters.Flexi.Manufacture.Internal;
using Anela.Heblo.Adapters.Flexi.Tests.Manufacture;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Domain.Features.Catalog.Lots;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Manufacture.Internal;

public class FefoConsumptionAllocatorTests
{
    private readonly FefoConsumptionAllocator _allocator = new FefoConsumptionAllocator();

    [Fact]
    public void Allocate_SingleLotCoversRequirement_ReturnsSingleConsumptionItem()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = new IngredientRequirement
            {
                ProductCode = ingredient.Code,
                ProductName = ingredient.Name,
                ProductType = ingredient.Type,
                RequiredAmount = 5.0m,
                HasLots = true
            }
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(ingredient, 10m, "LOT-A", new DateOnly(2025, 6, 1))
            }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        Assert.Single(result);
        var item = result[0];
        Assert.Equal(ingredient.Code, item.ProductCode);
        Assert.Equal("LOT-A", item.LotNumber);
        Assert.Equal(5.0m, item.Amount);
        Assert.Equal("PROD001", item.SourceProductCode);
    }

    [Fact]
    public void Allocate_MultipleLotsNeeded_UsesEarliestExpirationFirst()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = new IngredientRequirement
            {
                ProductCode = ingredient.Code,
                ProductName = ingredient.Name,
                ProductType = ingredient.Type,
                RequiredAmount = 15.0m,
                HasLots = true
            }
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                // Later expiration first in list - should be consumed second
                ManufactureTestData.CreateLot(ingredient, 10m, "LOT-B", new DateOnly(2025, 12, 1)),
                // Earlier expiration - should be consumed first (FEFO)
                ManufactureTestData.CreateLot(ingredient, 10m, "LOT-A", new DateOnly(2025, 6, 1))
            }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal("LOT-A", result[0].LotNumber); // Earlier expiry consumed first
        Assert.Equal(10.0m, result[0].Amount);
        Assert.Equal("LOT-B", result[1].LotNumber); // Later expiry consumed second
        Assert.Equal(5.0m, result[1].Amount);
    }

    [Fact]
    public void Allocate_InsufficientLots_ThrowsFlexiManufactureException()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = new IngredientRequirement
            {
                ProductCode = ingredient.Code,
                ProductName = ingredient.Name,
                ProductType = ingredient.Type,
                RequiredAmount = 20.0m,
                HasLots = true
            }
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(ingredient, 5m, "LOT-A", new DateOnly(2025, 6, 1))
            }
        };

        // Act & Assert
        var ex = Assert.Throws<FlexiManufactureException>(
            () => _allocator.Allocate(requirements, lots, "PROD001"));

        Assert.Equal(FlexiManufactureOperationKind.Allocation, ex.OperationKind);
        Assert.Contains(ingredient.Code, ex.Message);
    }

    [Fact]
    public void Allocate_RemainderWithinEpsilon_DoesNotThrow()
    {
        // Arrange - require 5.0, have 5.0009 (remainder = 5.0 - 5.0009... actually provide 4.9995 so remainder is within epsilon)
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = new IngredientRequirement
            {
                ProductCode = ingredient.Code,
                ProductName = ingredient.Name,
                ProductType = ingredient.Type,
                RequiredAmount = 5.0m,
                HasLots = true
            }
        };
        // Provide 5.0 + (epsilon - tiny bit) so remainder after consuming all is exactly 0
        // Actually: lot has 4.9995 (5.0 - 0.0005), remainder = 0.0005 < epsilon (0.001) → no throw
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(ingredient, 4.9995m, "LOT-A", new DateOnly(2025, 6, 1))
            }
        };

        // Act - should not throw
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        Assert.Single(result);
        Assert.Equal(4.9995m, result[0].Amount);
    }

    [Fact]
    public void Allocate_IngredientWithoutLots_ReturnsSingleItemForFullAmount()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Glycerol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 7.5m, hasLots: false)
        };

        // Act - no entry in lots dictionary for a lot-less ingredient
        var result = _allocator.Allocate(requirements, new Dictionary<string, List<CatalogLot>>(), "PROD001");

        // Assert
        var item = Assert.Single(result);
        Assert.Equal(ingredient.Code, item.ProductCode);
        Assert.Equal(ingredient.Name, item.ProductName);
        Assert.Equal(ingredient.Type, item.ProductType);
        Assert.Null(item.LotNumber);
        Assert.Null(item.Expiration);
        Assert.Equal(7.5m, item.Amount);
        Assert.Equal("PROD001", item.SourceProductCode);
    }

    [Fact]
    public void Allocate_MixedIngredientsWithAndWithoutLots_AllocatesEach()
    {
        // Arrange
        var withLots = ManufactureTestData.Materials.Bisabolol;
        var withoutLots = ManufactureTestData.Materials.Glycerol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [withLots.Code] = CreateRequirement(withLots, 15m, hasLots: true),
            [withoutLots.Code] = CreateRequirement(withoutLots, 3m, hasLots: false)
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [withLots.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(withLots, 8m, "LOT-LATE", new DateOnly(2026, 3, 1)),
                ManufactureTestData.CreateLot(withLots, 10m, "LOT-EARLY", new DateOnly(2025, 6, 1))
            }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        var lotItems = result.Where(i => i.ProductCode == withLots.Code).ToList();
        Assert.Equal(2, lotItems.Count);
        Assert.Equal("LOT-EARLY", lotItems[0].LotNumber);
        Assert.Equal(10m, lotItems[0].Amount);
        Assert.Equal("LOT-LATE", lotItems[1].LotNumber);
        Assert.Equal(5m, lotItems[1].Amount);

        var plainItem = Assert.Single(result, i => i.ProductCode == withoutLots.Code);
        Assert.Null(plainItem.LotNumber);
        Assert.Equal(3m, plainItem.Amount);

        Assert.All(result, i => Assert.Equal("PROD001", i.SourceProductCode));
    }

    [Fact]
    public void Allocate_LotWithNullExpiration_IsConsumedLast()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 12m, hasLots: true)
        };
        var noExpiry = ManufactureTestData.CreateLot(ingredient, 10m, "LOT-NOEXP", expiration: null);
        noExpiry.Id = 1; // lower Id must not win over a dated lot
        var dated = ManufactureTestData.CreateLot(ingredient, 10m, "LOT-DATED", new DateOnly(2099, 12, 31));
        dated.Id = 2;
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot> { noExpiry, dated }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal("LOT-DATED", result[0].LotNumber);
        Assert.Equal(new DateOnly(2099, 12, 31), result[0].Expiration);
        Assert.Equal(10m, result[0].Amount);
        Assert.Equal("LOT-NOEXP", result[1].LotNumber);
        Assert.Null(result[1].Expiration);
        Assert.Equal(2m, result[1].Amount);
    }

    [Fact]
    public void Allocate_LotsWithSameExpiration_AreConsumedInIdOrder()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 6m, hasLots: true)
        };
        var expiration = new DateOnly(2025, 6, 1);
        var higherId = ManufactureTestData.CreateLot(ingredient, 5m, "LOT-ID9", expiration);
        higherId.Id = 9;
        var lowerId = ManufactureTestData.CreateLot(ingredient, 5m, "LOT-ID3", expiration);
        lowerId.Id = 3;
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot> { higherId, lowerId }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal("LOT-ID3", result[0].LotNumber);
        Assert.Equal(5m, result[0].Amount);
        Assert.Equal("LOT-ID9", result[1].LotNumber);
        Assert.Equal(1m, result[1].Amount);
    }

    [Fact]
    public void Allocate_RequirementCoveredByEarlierLots_SkipsRemainingLots()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 10m, hasLots: true)
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(ingredient, 10m, "LOT-A", new DateOnly(2025, 6, 1)),
                ManufactureTestData.CreateLot(ingredient, 10m, "LOT-B", new DateOnly(2025, 12, 1))
            }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert - exact cover by the first lot, no zero-amount item for LOT-B
        var item = Assert.Single(result);
        Assert.Equal("LOT-A", item.LotNumber);
        Assert.Equal(10m, item.Amount);
    }

    [Fact]
    public void Allocate_ShortageAcrossMultipleLots_Throws()
    {
        // Arrange - lots cover 14.5 of 15 required; shortage 0.5 is well above epsilon
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 15m, hasLots: true)
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(ingredient, 10m, "LOT-A", new DateOnly(2025, 6, 1)),
                ManufactureTestData.CreateLot(ingredient, 4.5m, "LOT-B", new DateOnly(2025, 12, 1))
            }
        };

        // Act & Assert
        var ex = Assert.Throws<FlexiManufactureException>(
            () => _allocator.Allocate(requirements, lots, "PROD001"));

        Assert.Equal(FlexiManufactureOperationKind.Allocation, ex.OperationKind);
        Assert.Contains(ingredient.Code, ex.Message);
        Assert.Contains("0.500", ex.Message);
    }

    [Fact]
    public void Allocate_IngredientWithLotsButEmptyLotList_Throws()
    {
        // Arrange
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 1m, hasLots: true)
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>()
        };

        // Act & Assert
        var ex = Assert.Throws<FlexiManufactureException>(
            () => _allocator.Allocate(requirements, lots, "PROD001"));

        Assert.Equal(FlexiManufactureOperationKind.Allocation, ex.OperationKind);
    }

    [Fact]
    public void Allocate_RemainderExactlyEqualToEpsilon_DoesNotThrow()
    {
        // Arrange - remainder == AllocationEpsilon; the guard is strictly greater-than
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 5m, hasLots: true)
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(
                    ingredient, 5m - FefoConsumptionAllocator.AllocationEpsilon, "LOT-A", new DateOnly(2025, 6, 1))
            }
        };

        // Act
        var result = _allocator.Allocate(requirements, lots, "PROD001");

        // Assert
        var item = Assert.Single(result);
        Assert.Equal(4.999m, item.Amount);
    }

    [Fact]
    public void Allocate_RemainderJustAboveEpsilon_Throws()
    {
        // Arrange - remainder 0.0011 > AllocationEpsilon (0.001)
        var ingredient = ManufactureTestData.Materials.Bisabolol;
        var requirements = new Dictionary<string, IngredientRequirement>
        {
            [ingredient.Code] = CreateRequirement(ingredient, 5m, hasLots: true)
        };
        var lots = new Dictionary<string, List<CatalogLot>>
        {
            [ingredient.Code] = new List<CatalogLot>
            {
                ManufactureTestData.CreateLot(ingredient, 4.9989m, "LOT-A", new DateOnly(2025, 6, 1))
            }
        };

        // Act & Assert
        Assert.Throws<FlexiManufactureException>(
            () => _allocator.Allocate(requirements, lots, "PROD001"));
    }

    private static IngredientRequirement CreateRequirement(
        ManufactureTestData.TestProduct product,
        decimal requiredAmount,
        bool hasLots)
    {
        return new IngredientRequirement
        {
            ProductCode = product.Code,
            ProductName = product.Name,
            ProductType = product.Type,
            RequiredAmount = requiredAmount,
            HasLots = hasLots
        };
    }
}
