using System.Net;
using System.Reflection;
using Anela.Heblo.API.Controllers;
using Anela.Heblo.API.Infrastructure.Authentication;
using Anela.Heblo.Tests.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Controllers;

/// <summary>
/// Issue #4659: outside Staging/Development (real auth) the E2ETestController must not exist,
/// so /api/E2ETest/* answers a plain 404 instead of a 500 from a failed DI activation.
/// The "Test" environment (UseMockAuth=true) fails the same gate as Production.
/// </summary>
[Collection("WebApp")]
public class E2ETestControllerRoutingTests : IClassFixture<HebloWebApplicationFactory>
{
    private readonly HttpClient _client;

    public E2ETestControllerRoutingTests(HebloWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("POST", "/api/E2ETest/auth")]
    [InlineData("GET", "/api/E2ETest/env-info")]
    [InlineData("GET", "/api/E2ETest/auth-status")]
    [InlineData("GET", "/api/E2ETest/app")]
    [InlineData("GET", "/api/e2etest/app")]
    [InlineData("GET", "/api/E2ETest/health")]
    public async Task E2ETestRoutes_WhenE2EAuthNotRegistered_Return404(string method, string path)
    {
        var response = await _client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound,
            because: "E2E test routes must not exist outside Staging/Development with real auth");
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("GET")]
    public async Task UnmatchedApiRoute_Returns404_ForAnyMethod(string method)
    {
        var response = await _client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/does-not-exist"));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("Production", false, false)]
    [InlineData("Test", false, false)]
    [InlineData("Development", true, false)]
    [InlineData("Staging", true, false)]
    [InlineData("Staging", false, true)]
    [InlineData("Development", false, true)]
    public void Convention_KeepsController_OnlyWhenE2EAuthIsRegistered(string environmentName, bool useMockAuth, bool expectedPresent)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.Setup(e => e.EnvironmentName).Returns(environmentName);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["UseMockAuth"] = useMockAuth.ToString() })
            .Build();

        var application = new ApplicationModel();
        application.Controllers.Add(new ControllerModel(typeof(E2ETestController).GetTypeInfo(), Array.Empty<object>()));
        application.Controllers.Add(new ControllerModel(typeof(OtherController).GetTypeInfo(), Array.Empty<object>()));

        new E2ETestControllerConvention(E2ETestAuthenticationMiddleware.ShouldBeRegistered(configuration, environment.Object))
            .Apply(application);

        var remaining = application.Controllers.Select(c => c.ControllerType.AsType()).ToList();
        remaining.Should().Contain(typeof(OtherController));
        remaining.Contains(typeof(E2ETestController)).Should().Be(expectedPresent);
    }

    private sealed class OtherController : Microsoft.AspNetCore.Mvc.ControllerBase
    {
    }
}
