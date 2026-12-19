using System.Collections.Generic;
using System.Security.Claims;
using Anela.Heblo.API.Controllers;
using Anela.Heblo.API.Infrastructure.Authentication;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Controllers;

/// <summary>
/// ANE-46: GET /api/E2ETest/auth-status threw "An item with the same key has already been added"
/// (surfaced as 400) because the E2E identity carries many ClaimTypes.Role claims.
/// </summary>
public class E2ETestControllerAuthStatusTests
{
    private static E2ETestController CreateController(ClaimsPrincipal user)
    {
        var env = new Mock<IWebHostEnvironment>();
        env.SetupGet(e => e.EnvironmentName).Returns("Staging");

        return new E2ETestController(
            NullLogger<E2ETestController>.Instance,
            env.Object,
            new ConfigurationBuilder().Build(),
            Mock.Of<IServicePrincipalTokenValidator>(),
            Mock.Of<IE2ESessionService>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    [Fact]
    public void GetAuthStatus_UserWithDuplicateClaimTypes_ReturnsOkWithClaimsGroupedByType()
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "E2E Test User"),
            new Claim(ClaimTypes.Role, "super_user"),
            new Claim(ClaimTypes.Role, "products.catalog.read"),
        }, E2ESessionService.AuthenticationType);
        var controller = CreateController(new ClaimsPrincipal(identity));

        var result = controller.GetAuthStatus();

        var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        dynamic body = ok.Value!;
        ((bool)body.GetType().GetProperty("authenticated").GetValue(body)).Should().BeTrue();
        var user = body.GetType().GetProperty("user").GetValue(body);
        var claims = (Dictionary<string, string[]>)user.GetType().GetProperty("claims").GetValue(user);
        claims[ClaimTypes.Role].Should().BeEquivalentTo("super_user", "products.catalog.read");
        claims[ClaimTypes.Name].Should().Equal("E2E Test User");
    }
}
