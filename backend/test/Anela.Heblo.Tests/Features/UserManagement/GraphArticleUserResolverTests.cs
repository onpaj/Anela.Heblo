using Anela.Heblo.Application.Features.Article.Contracts;
using Anela.Heblo.Application.Features.UserManagement.Contracts;
using Anela.Heblo.Application.Features.UserManagement.Infrastructure;
using Anela.Heblo.Application.Features.UserManagement.Infrastructure.Exceptions;
using Anela.Heblo.Application.Features.UserManagement.Services;
using FluentAssertions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.UserManagement;

public class GraphArticleUserResolverTests
{
    private const string GroupId = "group-123";

    private readonly Mock<IGraphService> _graphMock = new();

    private GraphArticleUserResolver CreateResolver() => new(_graphMock.Object);

    [Fact]
    public async Task ResolveByGroupAsync_MapsMembersToArticleUserMatches()
    {
        _graphMock
            .Setup(g => g.GetGroupMembersAsync(GroupId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserDto>
            {
                new() { Id = "u1", DisplayName = "Alice", Email = "alice@example.com" },
                new() { Id = "u2", DisplayName = "Bob", Email = "bob@example.com" },
            });

        var result = await CreateResolver().ResolveByGroupAsync(GroupId, CancellationToken.None);

        result.Should().Equal(
            new ArticleUserMatch("u1", "Alice"),
            new ArticleUserMatch("u2", "Bob"));
    }

    [Fact]
    public async Task ResolveByGroupAsync_PassesGroupIdAndCancellationTokenToGraph()
    {
        using var cts = new CancellationTokenSource();
        _graphMock
            .Setup(g => g.GetGroupMembersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserDto>());

        var result = await CreateResolver().ResolveByGroupAsync(GroupId, cts.Token);

        result.Should().BeEmpty();
        _graphMock.Verify(g => g.GetGroupMembersAsync(GroupId, cts.Token), Times.Once);
    }

    [Fact]
    public async Task ResolveByGroupAsync_GraphServiceAuthException_ThrowsArticleUserResolverAuthExceptionWithInner()
    {
        var original = new GraphServiceAuthException("token acquisition failed", new Exception("msal"));
        _graphMock
            .Setup(g => g.GetGroupMembersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(original);

        var act = () => CreateResolver().ResolveByGroupAsync(GroupId, CancellationToken.None);

        var ex = await act.Should().ThrowExactlyAsync<ArticleUserResolverAuthException>();
        ex.Which.InnerException.Should().BeSameAs(original);
        ex.Which.Message.Should().Contain(GroupId);
    }

    [Fact]
    public async Task ResolveByGroupAsync_GraphServiceException_ThrowsArticleUserResolverServiceExceptionWithInner()
    {
        var original = new GraphServiceException("OData error", new Exception("odata"));
        _graphMock
            .Setup(g => g.GetGroupMembersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(original);

        var act = () => CreateResolver().ResolveByGroupAsync(GroupId, CancellationToken.None);

        var ex = await act.Should().ThrowExactlyAsync<ArticleUserResolverServiceException>();
        ex.Which.InnerException.Should().BeSameAs(original);
        ex.Which.Message.Should().Contain(GroupId);
    }

    [Fact]
    public async Task ResolveByGroupAsync_UnauthorizedAccessException_PropagatesUnchanged()
    {
        var original = new UnauthorizedAccessException("forbidden");
        _graphMock
            .Setup(g => g.GetGroupMembersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(original);

        var act = () => CreateResolver().ResolveByGroupAsync(GroupId, CancellationToken.None);

        var ex = await act.Should().ThrowExactlyAsync<UnauthorizedAccessException>();
        ex.Which.Should().BeSameAs(original);
    }

    [Fact]
    public async Task ResolveByGroupAsync_GenericException_PropagatesUnchanged()
    {
        var original = new InvalidOperationException("boom");
        _graphMock
            .Setup(g => g.GetGroupMembersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(original);

        var act = () => CreateResolver().ResolveByGroupAsync(GroupId, CancellationToken.None);

        var ex = await act.Should().ThrowExactlyAsync<InvalidOperationException>();
        ex.Which.Should().BeSameAs(original);
    }
}
