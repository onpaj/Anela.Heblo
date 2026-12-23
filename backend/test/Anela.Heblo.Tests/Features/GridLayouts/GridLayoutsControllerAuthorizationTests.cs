using System.Net;
using System.Reflection;
using Anela.Heblo.API.Controllers;
using Anela.Heblo.Tests.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;

namespace Anela.Heblo.Tests.Features.GridLayouts;

/// <summary>
/// Issue #4722: GridLayoutsController had no [Authorize], so an anonymous request reached the
/// handler, which threw and surfaced as 500. With [Authorize] the auth middleware answers 401.
/// The test host uses mock authentication (every request is authenticated), so the anonymous
/// case is guarded by asserting the attribute; the authenticated path is exercised over HTTP.
/// </summary>
[Collection("WebApp")]
public class GridLayoutsControllerAuthorizationTests : IClassFixture<HebloWebApplicationFactory>
{
    private readonly HttpClient _client;

    public GridLayoutsControllerAuthorizationTests(HebloWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public void Controller_RequiresAuthorization()
    {
        typeof(GridLayoutsController).GetCustomAttribute<AuthorizeAttribute>(inherit: true)
            .Should().NotBeNull("anonymous requests must get 401, not reach the handlers");

        foreach (var method in typeof(GridLayoutsController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            method.GetCustomAttribute<AllowAnonymousAttribute>().Should().BeNull($"{method.Name} must not be anonymous");
        }
    }

    [Fact]
    public async Task Get_Authenticated_DoesNotReturnUnauthorized()
    {
        var response = await _client.GetAsync("/api/GridLayouts/test-grid");

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
        response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }
}
