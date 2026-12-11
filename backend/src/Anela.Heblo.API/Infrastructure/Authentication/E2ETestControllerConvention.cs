using Anela.Heblo.API.Controllers;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace Anela.Heblo.API.Infrastructure.Authentication;

/// <summary>
/// Removes <see cref="E2ETestController"/> from the MVC application model whenever the E2E test
/// authentication stack is not registered (see <see cref="E2ETestAuthenticationMiddleware.ShouldBeRegistered(IConfiguration, IHostEnvironment)"/>).
/// Without this, the controller stays routed in Production while its dependencies and the
/// "E2ETestCookies" scheme are missing, so every /api/E2ETest/* request fails with a 500 from DI
/// instead of the intended 404. With the controller removed, those routes simply do not exist.
/// </summary>
public sealed class E2ETestControllerConvention : IApplicationModelConvention
{
    private readonly bool _e2eEnabled;

    public E2ETestControllerConvention(bool e2eEnabled)
    {
        _e2eEnabled = e2eEnabled;
    }

    public void Apply(ApplicationModel application)
    {
        if (_e2eEnabled)
        {
            return;
        }

        var e2eControllers = application.Controllers
            .Where(c => c.ControllerType.AsType() == typeof(E2ETestController))
            .ToList();

        foreach (var controller in e2eControllers)
        {
            application.Controllers.Remove(controller);
        }
    }
}
