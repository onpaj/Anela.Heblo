using Anela.Heblo.Domain.Features.Catalog.Stock;
using Anela.Heblo.Persistence;
using Anela.Heblo.Persistence.Catalog.Stock;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Anela.Heblo.Tests.Features.Catalog.Stock;

public sealed class StockUpOperationRepositoryTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly StockUpOperationRepository _repository;
    private int _sequence;

    public StockUpOperationRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: $"StockUpOperationRepositoryTests_{Guid.NewGuid()}")
            .Options;
        _context = new ApplicationDbContext(options);
        _repository = new StockUpOperationRepository(_context, NullLogger<StockUpOperationRepository>.Instance);
    }

    public void Dispose() => _context.Dispose();

    // ---- QueryAsync: state filter ----

    [Theory]
    [InlineData("Active")]
    [InlineData("active")]
    [InlineData("ACTIVE")]
    public async Task QueryAsync_ActiveAlias_ReturnsOnlyPendingSubmittedAndFailed(string stateFilter)
    {
        await SeedOneOfEachStateAsync();

        var (items, totalCount) = await _repository.QueryAsync(new StockUpOperationFilter { State = stateFilter });

        totalCount.Should().Be(3);
        items.Select(x => x.State).Should().BeEquivalentTo(new[]
        {
            StockUpOperationState.Pending,
            StockUpOperationState.Submitted,
            StockUpOperationState.Failed,
        });
        items.Should().NotContain(x => x.State == StockUpOperationState.Completed);
    }

    [Theory]
    [InlineData("Pending", StockUpOperationState.Pending)]
    [InlineData("submitted", StockUpOperationState.Submitted)]
    [InlineData("COMPLETED", StockUpOperationState.Completed)]
    [InlineData("Failed", StockUpOperationState.Failed)]
    public async Task QueryAsync_ExactStateName_FiltersCaseInsensitively(string stateFilter, StockUpOperationState expected)
    {
        await SeedOneOfEachStateAsync();

        var (items, totalCount) = await _repository.QueryAsync(new StockUpOperationFilter { State = stateFilter });

        totalCount.Should().Be(1);
        items.Should().ContainSingle().Which.State.Should().Be(expected);
    }

    // Pins the CURRENT behaviour: an unrecognised state string applies no state filter and
    // returns every record. Whether this should instead return nothing / throw is an open
    // product decision (see issue #4583 grooming comment). If the fallback is changed
    // deliberately, update this test together with the repository.
    [Theory]
    [InlineData("NotAState")]
    [InlineData("Activ")]
    public async Task QueryAsync_UnrecognisedState_AppliesNoStateFilter(string stateFilter)
    {
        await SeedOneOfEachStateAsync();

        var (items, totalCount) = await _repository.QueryAsync(new StockUpOperationFilter { State = stateFilter });

        totalCount.Should().Be(4);
        items.Should().HaveCount(4);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task QueryAsync_EmptyState_AppliesNoStateFilter(string? stateFilter)
    {
        await SeedOneOfEachStateAsync();

        var (_, totalCount) = await _repository.QueryAsync(new StockUpOperationFilter { State = stateFilter });

        totalCount.Should().Be(4);
    }

    // ---- QueryAsync: CreatedTo boundary ----

    [Fact]
    public async Task QueryAsync_CreatedTo_IncludesWholeDayAndExcludesNextMidnight()
    {
        var day = new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        await AddWithCreatedAtAsync("START", day);                                // 00:00:00 same day
        await AddWithCreatedAtAsync("END", day.AddDays(1).AddTicks(-1));          // 23:59:59.9999999 same day
        await AddWithCreatedAtAsync("NEXT", day.AddDays(1));                       // 00:00:00 next day

        // A time component on CreatedTo must be ignored (only the date part counts).
        var (items, totalCount) = await _repository.QueryAsync(new StockUpOperationFilter
        {
            CreatedTo = day.AddHours(8),
        });

        totalCount.Should().Be(2);
        items.Select(x => x.DocumentNumber).Should().BeEquivalentTo(new[] { "START", "END" });
    }

    [Fact]
    public async Task QueryAsync_CreatedFrom_IsInclusive()
    {
        var from = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        await AddWithCreatedAtAsync("BEFORE", from.AddTicks(-1));
        await AddWithCreatedAtAsync("AT", from);

        var (items, _) = await _repository.QueryAsync(new StockUpOperationFilter { CreatedFrom = from });

        items.Should().ContainSingle().Which.DocumentNumber.Should().Be("AT");
    }

    // ---- GetActiveCountsAsync ----

    [Fact]
    public async Task GetActiveCountsAsync_CountsEachActiveStateAndIgnoresCompleted()
    {
        await AddInStateAsync(StockUpOperationState.Pending);
        await AddInStateAsync(StockUpOperationState.Pending);
        await AddInStateAsync(StockUpOperationState.Submitted);
        await AddInStateAsync(StockUpOperationState.Failed);
        await AddInStateAsync(StockUpOperationState.Failed);
        await AddInStateAsync(StockUpOperationState.Failed);
        await AddInStateAsync(StockUpOperationState.Completed);

        var (pending, submitted, failed) = await _repository.GetActiveCountsAsync(null);

        pending.Should().Be(2);
        submitted.Should().Be(1);
        failed.Should().Be(3);
    }

    [Fact]
    public async Task GetActiveCountsAsync_FiltersBySourceType()
    {
        await AddInStateAsync(StockUpOperationState.Pending, StockUpSourceType.TransportBox);
        await AddInStateAsync(StockUpOperationState.Pending, StockUpSourceType.GiftPackageManufacture);
        await AddInStateAsync(StockUpOperationState.Failed, StockUpSourceType.GiftPackageManufacture);

        var (pending, submitted, failed) = await _repository.GetActiveCountsAsync(StockUpSourceType.GiftPackageManufacture);

        pending.Should().Be(1);
        submitted.Should().Be(0);
        failed.Should().Be(1);
    }

    [Fact]
    public async Task GetActiveCountsAsync_NoRows_ReturnsZeros()
    {
        var counts = await _repository.GetActiveCountsAsync(null);

        counts.Should().Be((0, 0, 0));
    }

    // ---- Enum ordinal / partial index contract ----

    // State is persisted as int and the partial index IX_StockUpOperations_State_Active filters on
    // the literal set IN (0, 1, 3). Renumbering the enum would silently break both the stored data
    // and the index match, so the ordinals are pinned here.
    [Theory]
    [InlineData(StockUpOperationState.Pending, 0)]
    [InlineData(StockUpOperationState.Submitted, 1)]
    [InlineData(StockUpOperationState.Completed, 2)]
    [InlineData(StockUpOperationState.Failed, 3)]
    public void StockUpOperationState_OrdinalsArePinned(StockUpOperationState state, int expected)
    {
        ((int)state).Should().Be(expected);
    }

    [Fact]
    public void ActiveStatePartialIndex_FilterMatchesActiveEnumOrdinals()
    {
        var model = _context.GetService<IDesignTimeModel>().Model;
        var index = model.FindEntityType(typeof(StockUpOperation))!
            .GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_StockUpOperations_State_Active");

        var expectedFilter =
            $"\"State\" IN ({(int)StockUpOperationState.Pending}, {(int)StockUpOperationState.Submitted}, {(int)StockUpOperationState.Failed})";
        index.GetFilter().Should().Be(expectedFilter);
    }

    // ---- helpers ----

    private async Task SeedOneOfEachStateAsync()
    {
        await AddInStateAsync(StockUpOperationState.Pending);
        await AddInStateAsync(StockUpOperationState.Submitted);
        await AddInStateAsync(StockUpOperationState.Completed);
        await AddInStateAsync(StockUpOperationState.Failed);
    }

    private async Task<StockUpOperation> AddInStateAsync(
        StockUpOperationState state,
        StockUpSourceType sourceType = StockUpSourceType.TransportBox)
    {
        var op = NewOperation($"DOC-{++_sequence}", sourceType);
        var now = DateTime.UtcNow;
        switch (state)
        {
            case StockUpOperationState.Pending:
                break;
            case StockUpOperationState.Submitted:
                op.MarkAsSubmitted(now);
                break;
            case StockUpOperationState.Completed:
                op.MarkAsCompleted(now);
                break;
            case StockUpOperationState.Failed:
                op.MarkAsFailed(now, "boom");
                break;
        }

        _context.Add(op);
        await _context.SaveChangesAsync();
        return op;
    }

    private async Task AddWithCreatedAtAsync(string documentNumber, DateTime createdAt)
    {
        var op = NewOperation(documentNumber, StockUpSourceType.TransportBox);
        _context.Add(op);
        _context.Entry(op).Property(x => x.CreatedAt).CurrentValue = createdAt;
        await _context.SaveChangesAsync();
    }

    private StockUpOperation NewOperation(string documentNumber, StockUpSourceType sourceType) =>
        new(documentNumber, "PROD-001", 5, sourceType, ++_sequence);
}
