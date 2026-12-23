using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Authorization;

/// <summary>
/// Guards against accidentally exposing an endpoint anonymously: every controller action must be
/// covered by an authorization attribute (on the action or the controller, including inherited ones)
/// or be explicitly marked [AllowAnonymous].
/// </summary>
public class ControllerAuthorizationPresenceTests
{
    private static IEnumerable<Type> AllControllers()
        => typeof(Anela.Heblo.API.Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);

    private static IEnumerable<MethodInfo> Actions(Type controller)
        => controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName
                        && m.GetCustomAttributes<NonActionAttribute>().Count() == 0
                        && m.GetCustomAttributes(inherit: true).OfType<IRouteTemplateProvider>().Any());

    private static bool IsCovered(ICustomAttributeProvider provider)
        => provider.GetCustomAttributes(inherit: true).Any(a => a is IAuthorizeData || a is IAllowAnonymous);

    [Fact]
    public void EveryControllerAction_HasAuthorizationOrExplicitAllowAnonymous()
    {
        var problems = new List<string>();
        foreach (var controller in AllControllers())
        {
            if (IsCovered(controller)) continue;
            foreach (var action in Actions(controller))
            {
                if (!IsCovered(action))
                    problems.Add($"{controller.Name}.{action.Name}");
            }
        }

        problems.Should().BeEmpty(
            "every controller action needs an authorization attribute (on the action or controller) or an explicit [AllowAnonymous]");
    }

    [Theory]
    [InlineData("InvoicesController")]
    [InlineData("DashboardController")]
    [InlineData("GridLayoutsController")]
    [InlineData("WeatherForecastController")]
    public void PreviouslyAnonymousControllers_RequireDefaultPolicy(string name)
    {
        var controller = AllControllers().Single(c => c.Name == name);

        controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Should().Contain(a => string.IsNullOrEmpty(a.Policy) && string.IsNullOrEmpty(a.Roles));
    }
}
