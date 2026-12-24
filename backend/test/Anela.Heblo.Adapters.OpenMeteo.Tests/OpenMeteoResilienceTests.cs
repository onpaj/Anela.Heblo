using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;

namespace Anela.Heblo.Adapters.OpenMeteo.Tests;

public class OpenMeteoResilienceTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly Func<int, HttpResponseMessage> _respond;
        public int Calls;

        public CountingHandler(Func<int, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(_respond(Interlocked.Increment(ref Calls)));
    }

    private static HttpClient CreateResilientClient(CountingHandler handler)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WeatherForecast:Cities:0:Name"] = "Praha",
                ["WeatherForecast:Cities:0:Latitude"] = "50.07",
                ["WeatherForecast:Cities:0:Longitude"] = "14.43",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOpenMeteoAdapter(config);
        services.AddHttpClient<OpenMeteoWeatherForecastClient>()
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IHttpClientFactory>()
            .CreateClient(nameof(OpenMeteoWeatherForecastClient));
    }

    [Fact]
    public async Task TransientFailure_IsRetried_AndEventuallySucceeds()
    {
        var handler = new CountingHandler(n => new HttpResponseMessage(
            n == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK));
        var client = CreateResilientClient(handler);

        var response = await client.GetAsync("https://api.open-meteo.com/v1/forecast");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task RepeatedFailures_OpenCircuitBreaker_AndFailFast()
    {
        var handler = new CountingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var client = CreateResilientClient(handler);

        // First call: initial attempt + 2 retries, all failing -> circuit opens.
        var first = await client.GetAsync("https://api.open-meteo.com/v1/forecast");
        first.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var callsAfterFirst = handler.Calls;
        callsAfterFirst.Should().Be(3);

        // Second call fails fast without reaching the upstream handler.
        await client.Invoking(c => c.GetAsync("https://api.open-meteo.com/v1/forecast"))
            .Should().ThrowAsync<BrokenCircuitException>();
        handler.Calls.Should().Be(callsAfterFirst);
    }
}
