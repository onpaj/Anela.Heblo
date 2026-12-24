using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Anela.Heblo.API.Controllers;
using Anela.Heblo.Domain.Features.Authorization;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Authorization;

public class GridLayoutsControllerAuthorizationTests
{
    [Fact]
    public void GridLayoutsController_IsNotGatedByFeatureAuthorize()
    {
        var attribute = typeof(GridLayoutsController).GetCustomAttribute<FeatureAuthorizeAttribute>();

        attribute.Should().BeNull(
            "grid column layouts are per-user UI preferences; every authenticated user " +
            "may persist their own, so the controller falls back to the default authenticated policy");
    }

    [Fact]
    public void GridLayoutsController_RequiresAuthorization_AndNoActionIsAnonymous()
    {
        // Issue #4722: without [Authorize] an anonymous request reached the handlers and returned 500.
        // The test host uses mock auth (every request authenticated), so the 401 is guarded via the attribute.
        typeof(GridLayoutsController).GetCustomAttribute<AuthorizeAttribute>(inherit: true)
            .Should().NotBeNull("anonymous requests must get 401 instead of reaching the handlers");

        foreach (var method in typeof(GridLayoutsController).GetMethods(
                     BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            method.GetCustomAttribute<AllowAnonymousAttribute>().Should().BeNull($"{method.Name} must not be anonymous");
        }
    }
}
