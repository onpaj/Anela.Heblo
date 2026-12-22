using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Anela.Heblo.Application.Features.Marketing.Contracts;
using Anela.Heblo.Application.Features.Marketing.UseCases.GetMarketingActions;
using Anela.Heblo.Domain.Features.Marketing;
using Anela.Heblo.Xcc.Persistance;
using FluentAssertions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Application.Marketing;

public class GetMarketingActionsHandlerTests
{
    private readonly Mock<IMarketingActionRepository> _repository = new();
    private readonly GetMarketingActionsHandler _handler;

    public GetMarketingActionsHandlerTests()
    {
        _repository
            .Setup(x => x.GetPagedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<MarketingActionType?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResult<MarketingAction>
            {
                Items = new List<MarketingAction>(),
                TotalCount = 0,
                PageNumber = 1,
                PageSize = 20,
            });

        _handler = new GetMarketingActionsHandler(_repository.Object);
    }

    [Fact]
    public async Task Handle_WhenActionTypeProvided_PropagatesItToRepository()
    {
        // Arrange
        var request = new GetMarketingActionsRequest { ActionType = MarketingActionType.Blog };

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _repository.Verify(
            r => r.GetPagedAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), MarketingActionType.Blog, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenActionTypeOmitted_PassesNullActionTypeToRepository()
    {
        // Arrange
        var request = new GetMarketingActionsRequest();

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _repository.Verify(
            r => r.GetPagedAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), null, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_PassesEveryRequestFieldToRepositoryInCorrectPosition()
    {
        // Arrange
        var request = new GetMarketingActionsRequest
        {
            PageNumber = 3,
            PageSize = 7,
            SearchTerm = "search",
            ActionType = MarketingActionType.Blog,
            StartDateFrom = new DateTime(2026, 1, 1),
            StartDateTo = new DateTime(2026, 2, 2),
            EndDateFrom = new DateTime(2026, 3, 3),
            EndDateTo = new DateTime(2026, 4, 4),
            ProductCodePrefix = "PREFIX",
            IncludeDeleted = true,
        };

        // Act
        await _handler.Handle(request, CancellationToken.None);

        // Assert
        _repository.Verify(
            r => r.GetPagedAsync(
                3, 7, "search", MarketingActionType.Blog,
                new DateTime(2026, 1, 1), new DateTime(2026, 2, 2),
                new DateTime(2026, 3, 3), new DateTime(2026, 4, 4),
                "PREFIX", true, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
