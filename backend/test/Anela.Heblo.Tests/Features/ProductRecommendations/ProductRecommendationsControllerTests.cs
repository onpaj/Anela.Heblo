using System.Reflection;
using Anela.Heblo.API.Controllers;
using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Authorization;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.ProductRecommendations;

public class ProductRecommendationsControllerTests
{
    private readonly Mock<IMediator> _mediator = new();
    private readonly ProductRecommendationsController _controller;

    public ProductRecommendationsControllerTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        _controller = new ProductRecommendationsController(_mediator.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() }
            }
        };
    }

    [Fact]
    public async Task Update_SetsIdFromRoute()
    {
        // Arrange
        UpdateProductRecommendationRequest? captured = null;
        _mediator
            .Setup(m => m.Send(It.IsAny<UpdateProductRecommendationRequest>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<UpdateProductRecommendationResponse>, CancellationToken>((r, _) => captured = (UpdateProductRecommendationRequest)r)
            .ReturnsAsync(new UpdateProductRecommendationResponse());

        // Act
        await _controller.Update(42, new UpdateProductRecommendationRequest { Id = 7, Text = "t" }, CancellationToken.None);

        // Assert
        captured.Should().NotBeNull();
        captured!.Id.Should().Be(42);
    }

    [Fact]
    public async Task Create_ReturnsOk_WhenSuccess()
    {
        // Arrange
        var expected = new CreateProductRecommendationResponse { Item = new ProductRecommendationDto { Id = 1 } };
        _mediator
            .Setup(m => m.Send(It.IsAny<CreateProductRecommendationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        // Act
        var result = await _controller.Create(new CreateProductRecommendationRequest(), CancellationToken.None);

        // Assert
        var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.StatusCode.Should().Be(200);
        ok.Value.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task Delete_NotFound_Returns404()
    {
        // Arrange
        _mediator
            .Setup(m => m.Send(It.IsAny<DeleteProductRecommendationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeleteProductRecommendationResponse(ErrorCodes.ProductRecommendationNotFound));

        // Act
        var result = await _controller.Delete(5, CancellationToken.None);

        // Assert
        var objectResult = result.Result.Should().BeAssignableTo<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(404);
    }

    [Fact]
    public void Controller_IsGatedByFeatureAuthorize_ForReadAccess()
    {
        // Act
        var attr = typeof(ProductRecommendationsController).GetCustomAttribute<FeatureAuthorizeAttribute>();

        // Assert
        attr.Should().NotBeNull("the read endpoints rely on the class-level guard");
        attr!.Feature.Should().Be(Feature.Customer_ProductRecommendations);
        attr.Level.Should().Be(AccessLevel.Read);
        attr.Roles.Should().Contain(AccessRoles.CustomerProductRecommendationsRead);
    }

    [Theory]
    [InlineData(nameof(ProductRecommendationsController.Create), true)]
    [InlineData(nameof(ProductRecommendationsController.Update), true)]
    [InlineData(nameof(ProductRecommendationsController.Delete), true)]
    [InlineData(nameof(ProductRecommendationsController.GetRecommendations), false)]
    [InlineData(nameof(ProductRecommendationsController.GetKeywords), false)]
    public void WriteActions_RequireWriteAccess(string action, bool requiresWrite)
    {
        // Arrange
        var method = typeof(ProductRecommendationsController).GetMethod(action)!;

        // Act
        var attr = method.GetCustomAttribute<FeatureAuthorizeAttribute>();

        // Assert
        if (requiresWrite)
        {
            attr.Should().NotBeNull();
            attr!.Level.Should().Be(AccessLevel.Write);
        }
        else
        {
            attr.Should().BeNull();
        }
    }
}
