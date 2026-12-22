using System.Net;
using Anela.Heblo.Adapters.Flexi.Analytics;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using Rem.FlexiBeeSDK.Client;
using Xunit;

namespace Anela.Heblo.Adapters.Flexi.Tests.Analytics;

public class LedgerFlexiIdReaderTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body) };

    private static string Page(int rowCount, params string[] ids) =>
        "{\"winstrom\":{\"@version\":\"1.0\",\"@rowCount\":\"" + rowCount + "\",\"ucetni-denik\":["
        + string.Join(",", ids.Select(i => "{\"idUcetniDenik\":" + i + "}")) + "]}}";

    private static (LedgerFlexiIdReader Reader, StubHandler Handler) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond, int pageSize = 2)
    {
        var handler = new StubHandler(respond);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, false));
        var reader = new LedgerFlexiIdReader(
            new FlexiBeeSettings { Server = "https://flexi.test/", Company = "acme", Login = "u", Password = "p" },
            factory.Object,
            Options.Create(new FlexiLedgerReconcileOptions { IdPageSize = pageSize, ThrottleMilliseconds = 0 }));
        return (reader, handler);
    }

    [Fact]
    public async Task Pages_until_row_count_is_reached_and_sends_filter_and_start()
    {
        var (reader, handler) = Create(req =>
            req.RequestUri!.Query.Contains("start=0") ? Json(Page(3, "10", "11"))
            : Json(Page(3, "12")));

        var result = await reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        result.Ids.Should().Equal(10L, 11L, 12L);
        result.RowCount.Should().Be(3);
        handler.Requests.Should().HaveCount(2);
        handler.Requests[0].AbsolutePath.Should().Be("/c/acme/ucetni-denik/(datUcto between '2026-11-01' '2026-11-30').json".Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29").Replace("'", "%27"));
        Uri.UnescapeDataString(handler.Requests[0].AbsolutePath).Should().Be("/c/acme/ucetni-denik/(datUcto between '2026-11-01' '2026-11-30').json");
        var query = Uri.UnescapeDataString(handler.Requests[0].Query);
        query.Should().NotContain("filter=");
        query.Should().Contain("detail=custom:idUcetniDenik").And.Contain("add-row-count=true").And.Contain("limit=2");
        handler.Requests[1].Query.Should().Contain("start=2");
    }

    [Fact]
    public async Task Accepts_quoted_ids_and_large_values()
    {
        var (reader, _) = Create(_ => Json(Page(1, "\"9223372036854775000\"")));

        var result = await reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        result.Ids.Should().Equal(9223372036854775000L);
    }

    [Fact]
    public async Task Zero_rows_returns_empty_list_with_zero_row_count()
    {
        var (reader, _) = Create(_ => Json(Page(0)));

        var result = await reader.ListIdsAsync(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));

        result.Ids.Should().BeEmpty();
        result.RowCount.Should().Be(0);
    }

    [Fact]
    public async Task Empty_page_before_row_count_is_returned_as_is_so_the_caller_sees_the_shortfall()
    {
        var (reader, _) = Create(req =>
            req.RequestUri!.Query.Contains("start=0") ? Json(Page(5, "1", "2")) : Json(Page(5)));

        var result = await reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        result.Ids.Should().HaveCount(2);
        result.RowCount.Should().Be(5);
    }

    [Fact]
    public async Task Row_count_above_the_cap_throws_after_the_first_page_without_reading_more()
    {
        var (reader, handler) = Create(_ => Json(Page(1_000_000, "1", "2")));

        var act = () => reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), maxRows: 100);

        var ex = (await act.Should().ThrowAsync<LedgerMonthTooLargeException>()).Which;
        ex.RowCount.Should().Be(1_000_000);
        ex.MaxRows.Should().Be(100);
        handler.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task Unfiltered_total_row_count_is_stopped_by_the_default_cap_after_the_first_page()
    {
        // Staging ignores a query-string filter and answers with the whole ledger (601281 rows).
        var (reader, handler) = Create(_ => Json(Page(601_281, "1", "2")));

        var act = () => reader.ListIdsAsync(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), maxRows: 200_000);

        var ex = (await act.Should().ThrowAsync<LedgerMonthTooLargeException>()).Which;
        ex.RowCount.Should().Be(601_281);
        handler.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task Row_count_within_the_cap_is_read_normally()
    {
        var (reader, _) = Create(_ => Json(Page(2, "1", "2")));

        var result = await reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), maxRows: 2);

        result.Ids.Should().Equal(1, 2);
    }

    [Fact]
    public async Task Http_error_throws_instead_of_returning_an_empty_list()
    {
        var (reader, _) = Create(_ => Json("boom", HttpStatusCode.InternalServerError));

        var act = () => reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        await act.Should().ThrowAsync<HttpRequestException>().WithMessage("*500*");
    }

    [Fact]
    public async Task Unparseable_body_throws()
    {
        var (reader, _) = Create(_ => Json("<html>login</html>"));

        var act = () => reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*could not be parsed*");
    }

    [Fact]
    public async Task Row_count_changing_between_pages_throws()
    {
        var (reader, _) = Create(req =>
            req.RequestUri!.Query.Contains("start=0") ? Json(Page(4, "1", "2")) : Json(Page(5, "3", "4")));

        var act = () => reader.ListIdsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*@rowCount changed*");
    }
}
