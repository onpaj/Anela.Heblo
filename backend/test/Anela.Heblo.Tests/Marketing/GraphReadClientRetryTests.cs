using System.Net;
using Anela.Heblo.Adapters.Microsoft365;
using Anela.Heblo.Application.Features.Marketing.Configuration;
using Anela.Heblo.Application.Features.Marketing.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Marketing;

public class GraphReadClientRetryTests
{
    private sealed class SequenceHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _responses;
        public int Calls { get; private set; }
        public SequenceHandler(params HttpStatusCode[] codes)
        {
            _responses = new Queue<Func<HttpResponseMessage>>(
                codes.Select<HttpStatusCode, Func<HttpResponseMessage>>(c => () => new HttpResponseMessage(c)));
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var next = _responses.Count > 1 ? _responses.Dequeue() : _responses.Peek();
            var response = next();
            response.RequestMessage = request; // real handlers set this
            return Task.FromResult(response);
        }
    }

    private static HttpClient BuildClient(string name, SequenceHandler handler)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<GraphReadRetryOptions>(o =>
        {
            o.MaxRetryAttempts = 3;
            o.BaseDelay = TimeSpan.FromMilliseconds(1);
        });
        // Production registration (no mock-auth keys => production branch); only the primary handler is replaced.
        services.AddMicrosoft365Adapter(new ConfigurationBuilder().Build());
        services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => handler);
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient(name);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task ReadClient_RetriesGetOnTransientStatus_ThenSucceeds(HttpStatusCode transient)
    {
        var handler = new SequenceHandler(transient, transient, HttpStatusCode.OK);
        var client = BuildClient("MicrosoftGraphRead", handler);

        var response = await client.GetAsync("https://graph.microsoft.com/v1.0/x");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task ReadClient_ExhaustedRetries_ReturnsLastTransientResponse()
    {
        var handler = new SequenceHandler(HttpStatusCode.BadGateway);
        var client = BuildClient("MicrosoftGraphRead", handler);

        var response = await client.GetAsync("https://graph.microsoft.com/v1.0/x");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(4, handler.Calls); // 1 + 3 retries
    }

    [Fact]
    public async Task ReadClient_DoesNotRetryNonTransientStatus()
    {
        var handler = new SequenceHandler(HttpStatusCode.NotFound);
        var client = BuildClient("MicrosoftGraphRead", handler);

        var response = await client.GetAsync("https://graph.microsoft.com/v1.0/x");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task ReadClient_DoesNotRetryNonGet(string method)
    {
        var handler = new SequenceHandler(HttpStatusCode.BadGateway, HttpStatusCode.OK);
        var client = BuildClient("MicrosoftGraphRead", handler);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "https://graph.microsoft.com/v1.0/x"));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task SharedClient_NeverRetries(string method)
    {
        var handler = new SequenceHandler(HttpStatusCode.BadGateway, HttpStatusCode.OK);
        var client = BuildClient("MicrosoftGraph", handler);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "https://graph.microsoft.com/v1.0/x"));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    private static (OutlookCalendarSyncService Service, SequenceHandler Handler) BuildService(params HttpStatusCode[] codes)
    {
        var handler = new SequenceHandler(codes);
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<GraphReadRetryOptions>(o =>
        {
            o.MaxRetryAttempts = 3;
            o.BaseDelay = TimeSpan.FromMilliseconds(1);
        });
        services.AddMicrosoft365Adapter(new ConfigurationBuilder().Build());
        services.AddHttpClient("MicrosoftGraphRead").ConfigurePrimaryHttpMessageHandler(() => handler);
        var factory = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();

        var token = new Mock<ITokenAcquisition>();
        token.Setup(t => t.GetAccessTokenForAppAsync(It.IsAny<string>(), null, null)).ReturnsAsync("t");
        var service = new OutlookCalendarSyncService(
            token.Object, factory,
            Options.Create(new MarketingCalendarOptions { GroupId = "g", PushEnabled = true }),
            new Mock<IMarketingCategoryMapper>().Object,
            NullLogger<OutlookCalendarSyncService>.Instance);
        return (service, handler);
    }

    [Fact]
    public async Task GetEventAsync_RetriesTransientThenReturnsNullOn404()
    {
        var (service, handler) = BuildService(HttpStatusCode.ServiceUnavailable, HttpStatusCode.NotFound);

        var result = await service.GetEventAsync("e1", CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ListEventsAsync_ExhaustedRetries_ThrowsOutlookCalendarSyncException()
    {
        var (service, handler) = BuildService(HttpStatusCode.BadGateway);

        await Assert.ThrowsAsync<OutlookCalendarSyncException>(() =>
            service.ListEventsAsync(DateTime.UtcNow, DateTime.UtcNow.AddDays(1), CancellationToken.None));
        Assert.Equal(4, handler.Calls);
    }
}
