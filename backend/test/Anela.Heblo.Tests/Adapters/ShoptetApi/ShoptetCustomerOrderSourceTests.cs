using System.Net;
using System.Text;
using Anela.Heblo.Adapters.ShoptetApi.CustomerOrders;
using FluentAssertions;

namespace Anela.Heblo.Tests.Adapters.ShoptetApi;

public class ShoptetCustomerOrderSourceTests
{
    private readonly List<HttpRequestMessage> _requests = new();

    private ShoptetCustomerOrderSource Build(Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        var http = new HttpClient(new FakeDelegatingHandler(req =>
        {
            _requests.Add(req);
            return handler(req);
        }))
        { BaseAddress = new Uri("https://fake.shoptet.cz") };
        return new ShoptetCustomerOrderSource(http);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string ListPage(int page, int pageCount, params string[] codes) =>
        "{\"data\":{\"orders\":[" +
        string.Join(",", codes.Select(c => $"{{\"code\":\"{c}\",\"email\":\"jana@example.cz\",\"creationTime\":\"2026-12-01T10:00:00+0100\"}}")) +
        $"],\"paginator\":{{\"totalCount\":0,\"page\":{page},\"pageCount\":{pageCount},\"itemsOnPage\":0,\"itemsPerPage\":50}}}}}}";

    [Fact]
    public async Task FindByEmail_SendsExactEmailFilter_AndStopsOnLastPage()
    {
        var source = Build(req =>
        {
            var page = req.RequestUri!.Query.Contains("page=2") ? 2 : 1;
            return Json(ListPage(page, 2, $"P{page}"));
        });

        var result = await source.FindByEmailAsync("jana+test@example.cz", maxPages: 4);

        result.Orders.Select(o => o.Code).Should().Equal("P1", "P2");
        result.Orders[0].CreationTime.Should().Be(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(1)));
        result.Truncated.Should().BeFalse();
        _requests.Should().HaveCount(2);
        _requests.Should().OnlyContain(r => r.Method == HttpMethod.Get);
        _requests[0].RequestUri!.Query.Should().Contain("email=jana%2Btest%40example.cz");
    }

    [Fact]
    public async Task FindByEmail_StopsAtPageCap_AndReportsTruncation()
    {
        var source = Build(_ => Json(ListPage(1, 9, "X")));

        var result = await source.FindByEmailAsync("jana@example.cz", maxPages: 2);

        _requests.Should().HaveCount(2);
        result.Truncated.Should().BeTrue();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"data\":null}")]
    public async Task FindByEmail_EmptyOrMissingPage_IsNotReportedAsTruncated(HttpStatusCode status, string body)
    {
        var source = Build(_ => Json(body, status));

        var result = await source.FindByEmailAsync("jana@example.cz", maxPages: 4);

        result.Orders.Should().BeEmpty();
        result.Truncated.Should().BeFalse();
        _requests.Should().ContainSingle();
    }

    [Fact]
    public async Task GetByCode_MapsDetail()
    {
        var source = Build(_ => Json("""
            {"data":{"order":{
              "code":"2026001","email":"Jana@Example.cz","creationTime":"2026-12-01T10:00:00+0100","paid":null,
              "status":{"id":-2,"name":"Vyřizuje se"},
              "price":{"currencyCode":"CZK","withVat":"450.00","toPay":"450.00"},
              "paymentMethod":{"guid":"g1","name":"Platba kartou"},
              "shipping":{"guid":"g2","name":"PPL do ruky"},
              "items":[
                {"itemType":"product","name":"Krém","variantName":"50 ml","amount":2.000,"amountUnit":"ks","purchasePrice":{"withoutVat":"80.00"}},
                {"itemType":"shipping","name":"PPL do ruky","amount":1.000}
              ]}}}
            """));

        var order = await source.GetByCodeAsync("2026001");

        order!.Code.Should().Be("2026001");
        order.Email.Should().Be("Jana@Example.cz");
        order.StatusName.Should().Be("Vyřizuje se");
        order.Paid.Should().BeNull();
        order.TotalWithVat.Should().Be(450m);
        order.CurrencyCode.Should().Be("CZK");
        order.PaymentMethodName.Should().Be("Platba kartou");
        order.ShippingMethodName.Should().Be("PPL do ruky");
        order.Lines.Should().HaveCount(2);
        order.Lines[0].Amount.Should().Be(2m);
        order.Lines[0].VariantName.Should().Be("50 ml");
        _requests.Single().RequestUri!.AbsolutePath.Should().Be("/api/orders/2026001");
    }

    [Fact]
    public async Task GetByCode_404_ReturnsNull()
    {
        var source = Build(_ => Json("{\"data\":null,\"errors\":[{\"errorCode\":\"order-not-found\"}]}", HttpStatusCode.NotFound));

        (await source.GetByCodeAsync("nope")).Should().BeNull();
    }

    [Fact]
    public async Task GetByCode_ServerError_Throws_WithoutLeakingQuery()
    {
        var source = Build(_ => Json("{}", HttpStatusCode.InternalServerError));

        var act = () => source.GetByCodeAsync("2026001");

        (await act.Should().ThrowAsync<HttpRequestException>()).Which.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task FindByEmail_ErrorMessage_DoesNotContainTheEmail()
    {
        var source = Build(_ => Json("{}", HttpStatusCode.TooManyRequests));

        var act = () => source.FindByEmailAsync("jana@example.cz", 1);

        (await act.Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().NotContain("jana");
    }

    [Fact]
    public async Task GetSystemHistory_RequestsSystemOnly_AndDropsStaffEntries()
    {
        var source = Build(_ => Json("""
            {"data":{"orderHistory":[
              {"id":1,"creationTime":"2026-12-01T10:00:00+0100","text":"Stav objednávky změněn na \"Vyřizuje se\"","system":true,"type":"system","user":{"id":"system","name":"Shoptet"}},
              {"id":2,"creationTime":"2026-12-01T11:00:00+0100","text":"Interní: zákazník je problémový","system":false,"type":"system","user":{"id":"x@anela.cz","name":"Staff"}}
            ]}}
            """));

        var history = await source.GetSystemHistoryAsync("2026001");

        history.Should().ContainSingle().Which.Text.Should().Be("Stav objednávky změněn na \"Vyřizuje se\"");
        _requests.Single().RequestUri!.PathAndQuery.Should().Be("/api/orders/2026001/history?system=true");
    }

    [Fact]
    public async Task GetSystemHistory_EntryWithoutSystemFlag_IsDropped()
    {
        var source = Build(_ => Json("""
            {"data":{"orderHistory":[
              {"id":3,"creationTime":"2026-12-01T12:00:00+0100","text":"Interní poznámka","type":"system","user":{"id":"x@anela.cz","name":"Staff"}}
            ]}}
            """));

        (await source.GetSystemHistoryAsync("2026001")).Should().BeEmpty();
    }

    [Fact]
    public async Task GetSystemHistory_KeepsOnlyStatusChanges_EvenWhenOtherEntriesAreFlaggedSystem()
    {
        // Mirrors the test-store probe: an API remark posted with type "system" and the e-mail notification
        // both come back with system=true / type=system and must not reach the agent.
        var source = Build(_ => Json("""
            {"data":{"orderHistory":[
              {"id":1,"creationTime":"2026-12-01T10:00:00+0100","text":"Stav objednávky změněn na \"Stornována\"","system":true,"type":"system","user":{"name":"Private API: TEST"}},
              {"id":2,"creationTime":"2026-12-01T10:01:00+0100","text":"Informační e-mail \"[Anela.cz] Stornovaná objednávka 2026001\" odeslán na jana@example.cz","system":true,"type":"system","user":{"name":"Private API: TEST"}},
              {"id":3,"creationTime":"2026-12-01T10:02:00+0100","text":"Interní: zákazník je problémový","system":true,"type":"system","user":{"name":"Private API: TEST"}},
              {"id":4,"creationTime":"2026-12-01T10:03:00+0100","text":"Stav objednávky změněn na \"X\"\nInterní dovětek","system":true,"type":"system","user":{"name":"Private API: TEST"}}
            ]}}
            """));

        var history = await source.GetSystemHistoryAsync("2026001");

        history.Should().ContainSingle().Which.Text.Should().Be("Stav objednávky změněn na \"Stornována\"");
    }

    [Fact]
    public async Task GetActivePackages_SkipsCancelledShipments()
    {
        var source = Build(_ => Json("""
            {"data":{"items":[
              {"guid":"0190a0a0-0000-7000-8000-000000000001","status":"canceled","packages":[{"trackingNumber":"OLD","trackingUrl":"https://t/OLD"}]},
              {"guid":"0190a0a0-0000-7000-8000-000000000002","status":"created","packages":[{"trackingNumber":"NEW","trackingUrl":"https://t/NEW","labelZpl":"^XA^XZ"}]}
            ]},"errors":[]}
            """));

        var packages = await source.GetActivePackagesAsync("2026001");

        packages.Should().ContainSingle();
        packages[0].TrackingNumber.Should().Be("NEW");
        packages[0].TrackingUrl.Should().Be("https://t/NEW");
        packages[0].ShipmentStatus.Should().Be("created");
    }

    [Fact]
    public async Task GetActivePackages_404_ReturnsEmpty()
    {
        var source = Build(_ => Json("{\"data\":null,\"errors\":[{\"errorCode\":\"shipment-not-found\"}]}", HttpStatusCode.NotFound));

        (await source.GetActivePackagesAsync("2026001")).Should().BeEmpty();
    }
}
