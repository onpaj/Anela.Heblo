using Anela.Heblo.Adapters.ShoptetApi.Analytics;
using Anela.Heblo.Adapters.ShoptetApi.Analytics.Model;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Adapters.Shoptet.Tests.Analytics;

public class ShoptetPagingTests
{
    private const string Description = "orders 2026-01-01..2026-01-31";

    private static ShoptetPaginatorDto Paginator(int pageCount, int totalCount) =>
        new() { PageCount = pageCount, TotalCount = totalCount };

    [Fact]
    public void IsLastPage_throws_when_paginator_is_missing()
    {
        var act = () => ShoptetPaging.IsLastPage(null, itemsOnPage: 50, page: 1, Description);

        act.Should().Throw<ShoptetOrderSyncException>()
            .WithMessage($"*no paginator for {Description} page 1*");
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(3, 4)]
    public void IsLastPage_returns_true_when_page_reaches_page_count(int pageCount, int page)
    {
        var result = ShoptetPaging.IsLastPage(Paginator(pageCount, 120), itemsOnPage: 20, page, Description);

        result.Should().BeTrue();
    }

    [Fact]
    public void IsLastPage_returns_true_for_an_empty_final_page()
    {
        // An empty page that is also the last one is the end of the series, not a truncation.
        var result = ShoptetPaging.IsLastPage(Paginator(pageCount: 1, totalCount: 0), itemsOnPage: 0, page: 1, Description);

        result.Should().BeTrue();
    }

    [Fact]
    public void IsLastPage_throws_when_page_is_empty_but_more_pages_were_promised()
    {
        var act = () => ShoptetPaging.IsLastPage(Paginator(pageCount: 3, totalCount: 120), itemsOnPage: 0, page: 2, Description);

        act.Should().Throw<ShoptetOrderSyncException>()
            .WithMessage($"*empty {Description} page 2 of 3 (totalCount=120)*");
    }

    [Fact]
    public void IsLastPage_returns_false_when_page_has_items_and_more_pages_remain()
    {
        var result = ShoptetPaging.IsLastPage(Paginator(pageCount: 3, totalCount: 120), itemsOnPage: 50, page: 1, Description);

        result.Should().BeFalse();
    }

    [Fact]
    public void EnsureComplete_throws_when_fewer_rows_were_collected_than_promised()
    {
        var act = () => ShoptetPaging.EnsureComplete(Paginator(pageCount: 3, totalCount: 120), collected: 119, Description);

        act.Should().Throw<ShoptetOrderSyncException>()
            .WithMessage($"*totalCount=120 for {Description} but only 119 rows were read*");
    }

    [Theory]
    [InlineData(120)]
    [InlineData(125)]
    public void EnsureComplete_does_not_throw_when_collected_meets_or_exceeds_total(int collected)
    {
        var act = () => ShoptetPaging.EnsureComplete(Paginator(pageCount: 3, totalCount: 120), collected, Description);

        act.Should().NotThrow();
    }

    [Fact]
    public void EnsureComplete_does_not_throw_when_paginator_is_missing()
    {
        var act = () => ShoptetPaging.EnsureComplete(null, collected: 0, Description);

        act.Should().NotThrow();
    }
}
