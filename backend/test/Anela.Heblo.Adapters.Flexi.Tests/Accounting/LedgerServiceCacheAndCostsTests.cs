using Anela.Heblo.Adapters.Flexi.Accounting.Ledger;
using Anela.Heblo.Domain.Accounting.Ledger;
using AutoMapper;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Rem.FlexiBeeSDK.Client.Clients.Accounting.Ledger;
using Rem.FlexiBeeSDK.Model.Accounting.Ledger;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Accounting;

public class LedgerServiceCacheAndCostsTests : IDisposable
{
    private static readonly DateTime From = new(2026, 1, 1);
    private static readonly DateTime To = new(2026, 1, 31);

    private readonly Mock<ILedgerClient> _client = new();
    private readonly Mock<IMapper> _mapper = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly LedgerService _service;

    private List<LedgerItem> _mappedItems = new();

    public LedgerServiceCacheAndCostsTests()
    {
        _client
            .Setup(x => x.GetAsync(
                It.IsAny<DateTime>(), It.IsAny<DateTime>(),
                It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<string>>(),
                It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LedgerItemFlexiDto>());

        // Fresh list per call so reference equality proves the cache served the result.
        _mapper
            .Setup(x => x.Map<List<LedgerItem>>(It.IsAny<object>()))
            .Returns(() => new List<LedgerItem>(_mappedItems));

        _service = new LedgerService(
            _client.Object,
            _cache,
            _mapper.Object,
            NullLogger<LedgerService>.Instance,
            Options.Create(new FlexiLedgerOptions()),
            TimeProvider.System);
    }

    public void Dispose() => _cache.Dispose();

    private void VerifyClientCalls(Times times) =>
        _client.Verify(x => x.GetAsync(
            It.IsAny<DateTime>(), It.IsAny<DateTime>(),
            It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<string>>(),
            It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), times);

    [Fact]
    public async Task GetLedgerItems_WhenCacheHasEntry_ReturnsCachedResultWithoutCallingClient()
    {
        IList<LedgerItem> cached = new List<LedgerItem> { new() { Amount = 42m } };
        _cache.Set("ledger_20260101_20260131_52__DEPT", cached);

        var result = await _service.GetLedgerItems(From, To, ["52"], null, "DEPT");

        result.Should().BeSameAs(cached);
        VerifyClientCalls(Times.Never());
    }

    [Fact]
    public async Task GetLedgerItems_SecondIdenticalCall_IsServedFromCache()
    {
        var first = await _service.GetLedgerItems(From, To, ["51", "52"], ["6"], "DEPT");
        var second = await _service.GetLedgerItems(From, To, ["51", "52"], ["6"], "DEPT");

        second.Should().BeSameAs(first);
        VerifyClientCalls(Times.Once());
    }

    [Fact]
    public async Task GetLedgerItems_DifferentDepartment_UsesSeparateCacheEntry()
    {
        await _service.GetLedgerItems(From, To, ["52"], null, "A");
        await _service.GetLedgerItems(From, To, ["52"], null, "B");

        VerifyClientCalls(Times.Exactly(2));
    }

    [Fact]
    public async Task GetCosts_GroupsByDayAndDepartment_SumsAmounts_OrdersByDate()
    {
        _mappedItems = new List<LedgerItem>
        {
            new() { Date = new DateTime(2026, 1, 3, 9, 0, 0), Department = "A", Amount = 10m },
            new() { Date = new DateTime(2026, 1, 1, 8, 30, 0), Department = "A", Amount = 100m },
            new() { Date = new DateTime(2026, 1, 1, 23, 59, 59), Department = "A", Amount = 50.5m },
            new() { Date = new DateTime(2026, 1, 1, 12, 0, 0), Department = "B", Amount = 7m },
            new() { Date = new DateTime(2026, 1, 2, 0, 0, 0), Department = "A", Amount = 1m },
            new() { Date = new DateTime(2026, 1, 3, 18, 0, 0), Department = "A", Amount = -4m },
        };

        var result = await _service.GetCosts(From, To, ["51"]);

        result.Select(r => r.Date).Should().BeInAscendingOrder();
        result.Should().AllSatisfy(r => r.Date.TimeOfDay.Should().Be(TimeSpan.Zero));
        result.Should().HaveCount(4);
        result.Should().ContainEquivalentOf(new CostStatistics { Date = new DateTime(2026, 1, 1), Department = "A", Cost = 150.5m });
        result.Should().ContainEquivalentOf(new CostStatistics { Date = new DateTime(2026, 1, 1), Department = "B", Cost = 7m });
        result.Should().ContainEquivalentOf(new CostStatistics { Date = new DateTime(2026, 1, 2), Department = "A", Cost = 1m });
        result.Should().ContainEquivalentOf(new CostStatistics { Date = new DateTime(2026, 1, 3), Department = "A", Cost = 6m });
    }

    [Fact]
    public async Task GetCosts_NoLedgerItems_ReturnsEmpty()
    {
        var result = await _service.GetCosts(From, To, ["51"]);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPersonalCosts_QueriesDebitPrefix52ForDepartment()
    {
        await _service.GetPersonalCosts(From, To, "DEPT");

        _client.Verify(x => x.GetAsync(
            From, To,
            It.Is<IEnumerable<string>>(p => p.SequenceEqual(new[] { "52" })),
            It.Is<IEnumerable<string>>(p => !p.Any()),
            "DEPT", It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetDirectCosts_QueriesDebitPrefixes51And52ForDepartment()
    {
        await _service.GetDirectCosts(From, To, "DEPT");

        _client.Verify(x => x.GetAsync(
            From, To,
            It.Is<IEnumerable<string>>(p => p.SequenceEqual(new[] { "51", "52" })),
            It.Is<IEnumerable<string>>(p => !p.Any()),
            "DEPT", It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
