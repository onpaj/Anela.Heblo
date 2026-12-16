using System.Reflection;
using Anela.Heblo.API.Controllers;
using Anela.Heblo.Application.Features.MeetingTasks.Services;
using Anela.Heblo.Application.Features.MeetingTasks.UseCases.GetPlaudDiagnostics;
using Anela.Heblo.Domain.Features.Authorization;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Controllers;

public class PlaudDiagnosticsControllerTests
{
    private readonly Mock<IMediator> _mediator = new();
    private readonly PlaudDiagnosticsController _controller;

    public PlaudDiagnosticsControllerTests()
    {
        _controller = new PlaudDiagnosticsController(_mediator.Object);
    }

    [Fact]
    public void Controller_IsGatedByAdminIntegrationDiagnosticsRead()
    {
        var attribute = typeof(PlaudDiagnosticsController).GetCustomAttribute<FeatureAuthorizeAttribute>();

        attribute.Should().NotBeNull();
        attribute!.Roles.Should().Be(AccessRoles.AdminIntegrationDiagnosticsRead);
        AccessRoles.AdminIntegrationDiagnosticsRead.Should().Be("admin.integration_diagnostics.read");
    }

    [Fact]
    public void Controller_RouteIsApiAdminPlaud()
    {
        typeof(PlaudDiagnosticsController).GetCustomAttribute<RouteAttribute>()!.Template.Should().Be("api/admin/plaud");
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(366, 50)]
    [InlineData(-1, 50)]
    [InlineData(14, 9)]
    [InlineData(14, 101)]
    public async Task Get_Returns400_ForOutOfRangeParameters(int days, int pageSize)
    {
        var result = await _controller.GetDiagnostics(days, pageSize, default);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
        _mediator.Verify(m => m.Send(It.IsAny<GetPlaudDiagnosticsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(365, 100)]
    public async Task Get_Returns200_AtRangeBoundaries(int days, int pageSize)
    {
        var response = new GetPlaudDiagnosticsResponse();
        _mediator.Setup(m => m.Send(It.Is<GetPlaudDiagnosticsRequest>(r => r.Days == days && r.FilesPageSize == pageSize), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        var result = await _controller.GetDiagnostics(days, pageSize, default);

        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(response);
    }

    [Fact]
    public async Task Get_Returns409WithPlaudBusyBody_WhenBusy()
    {
        _mediator.Setup(m => m.Send(It.IsAny<GetPlaudDiagnosticsRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PlaudBusyException());

        var result = await _controller.GetDiagnostics(14, 50, default);

        var conflict = result.Result.Should().BeOfType<ObjectResult>().Subject;
        conflict.StatusCode.Should().Be(409);
        var body = conflict.Value.Should().BeOfType<PlaudBusyResponse>().Subject;
        body.Error.Should().Be("PlaudBusy");
        body.Message.Should().Be("Plaud polling is running, try again in a minute.");
    }
}
