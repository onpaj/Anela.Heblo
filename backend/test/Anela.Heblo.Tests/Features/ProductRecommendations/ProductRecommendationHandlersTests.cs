using Anela.Heblo.Application.Features.ProductRecommendations.Contracts;
using Anela.Heblo.Application.Features.ProductRecommendations.Services;
using Anela.Heblo.Application.Features.ProductRecommendations.UseCases.CreateProductRecommendation;
using Anela.Heblo.Application.Features.ProductRecommendations.UseCases.DeleteProductRecommendation;
using Anela.Heblo.Application.Features.ProductRecommendations.UseCases.GetProductRecommendations;
using Anela.Heblo.Application.Features.ProductRecommendations.UseCases.GetRecommendationKeywords;
using Anela.Heblo.Application.Features.ProductRecommendations.UseCases.UpdateProductRecommendation;
using Anela.Heblo.Application.Shared;
using Anela.Heblo.Domain.Features.Catalog;
using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Domain.Features.Users;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Features.ProductRecommendations;

public class ProductRecommendationHandlersTests
{
    private readonly Mock<IProductRecommendationRepository> _repo = new();
    private readonly Mock<ICatalogRepository> _catalog = new();
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly ProductFamilyKeyResolver _resolver;

    public ProductRecommendationHandlersTests()
    {
        _resolver = new ProductFamilyKeyResolver(_catalog.Object);
        _catalog.Setup(x => x.GetByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string code, CancellationToken _) =>
                new CatalogAggregate { ProductCode = code, Type = ProductType.Product });
        LoginAs("u1", "Alice");
    }

    private void LoginAs(string id, string name) =>
        _user.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser(id, name, null, true));

    private void Logout() =>
        _user.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser(null, null, null, false));

    private static ProductRecommendation Existing(int id = 5) =>
        ProductRecommendation.Create(RecommendationKeyType.ProductFamily, "AKL001", "old",
            new[] { "a" }, "creator", "Creator", DateTime.UtcNow.AddDays(-1));

    [Fact]
    public async Task List_ReturnsRecordsOfWholeFamily()
    {
        var entity = Existing();
        entity.Id = 5;
        _repo.Setup(x => x.GetActiveByKeyAsync(RecommendationKeyType.ProductFamily, "AKL001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { entity });
        var handler = new GetProductRecommendationsHandler(_repo.Object, _resolver);

        var result = await handler.Handle(new GetProductRecommendationsRequest { ProductCode = "AKL001100" }, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.ProductKey.Should().Be("AKL001");
        result.Items.Should().ContainSingle().Which.Should().Match<ProductRecommendationDto>(
            d => d.Id == 5 && d.Text == "old" && d.ProductKey == "AKL001" && d.CreatedByUsername == "Creator");
    }

    [Fact]
    public async Task Create_StoresKeyDerivedFromCatalog_AndCurrentUser()
    {
        ProductRecommendation? added = null;
        _repo.Setup(x => x.AddAsync(It.IsAny<ProductRecommendation>(), It.IsAny<CancellationToken>()))
            .Callback<ProductRecommendation, CancellationToken>((e, _) => added = e)
            .Returns(Task.CompletedTask);
        var handler = new CreateProductRecommendationHandler(_repo.Object, _resolver, _user.Object);

        var result = await handler.Handle(new CreateProductRecommendationRequest
        {
            ProductCode = "AKL001030",
            Text = " tip ",
            Keywords = new List<string> { " a ", "A", "b" }
        }, CancellationToken.None);

        result.Success.Should().BeTrue();
        added.Should().NotBeNull();
        added!.ProductKey.Should().Be("AKL001");
        added.CreatedByUserId.Should().Be("u1");
        added.Text.Should().Be("tip");
        added.Keywords.Should().Equal("a", "b");
        result.Item.ProductKey.Should().Be("AKL001");
        _repo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_InvalidText_Returns4102_DoesNotSave()
    {
        var handler = new CreateProductRecommendationHandler(_repo.Object, _resolver, _user.Object);

        var result = await handler.Handle(new CreateProductRecommendationRequest { ProductCode = "AKL001030", Text = " " }, CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationInvalidText);
        result.Params.Should().Contain("reason", "text_required");
        _repo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_TooManyKeywords_Returns4103_DoesNotSave()
    {
        var handler = new CreateProductRecommendationHandler(_repo.Object, _resolver, _user.Object);
        var keywords = Enumerable.Range(0, 21).Select(i => $"k{i}").ToList();

        var result = await handler.Handle(new CreateProductRecommendationRequest { ProductCode = "AKL001030", Text = "x", Keywords = keywords }, CancellationToken.None);

        result.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationInvalidKeywords);
        result.Params.Should().Contain("reason", "too_many_keywords");
        _repo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_RejectsUnknownProduct()
    {
        _catalog.Setup(x => x.GetByIdAsync("NOPE", It.IsAny<CancellationToken>())).ReturnsAsync((CatalogAggregate?)null);
        var handler = new CreateProductRecommendationHandler(_repo.Object, _resolver, _user.Object);

        var result = await handler.Handle(new CreateProductRecommendationRequest { ProductCode = "NOPE", Text = "x" }, CancellationToken.None);

        result.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationProductNotFound);
        result.Params.Should().Contain("productCode", "NOPE");
    }

    [Fact]
    public async Task Create_RejectsMaterial()
    {
        _catalog.Setup(x => x.GetByIdAsync("MAT001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CatalogAggregate { ProductCode = "MAT001", Type = ProductType.Material });
        var handler = new CreateProductRecommendationHandler(_repo.Object, _resolver, _user.Object);

        var result = await handler.Handle(new CreateProductRecommendationRequest { ProductCode = "MAT001", Text = "x" }, CancellationToken.None);

        result.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationProductTypeNotSupported);
    }

    [Fact]
    public async Task Update_ChangesTextAndKeywords_SetsModifiedBy()
    {
        var entity = Existing();
        entity.Id = 5;
        _repo.Setup(x => x.GetActiveByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync(entity);
        var handler = new UpdateProductRecommendationHandler(_repo.Object, _user.Object);

        var result = await handler.Handle(new UpdateProductRecommendationRequest { Id = 5, Text = "new", Keywords = new List<string> { "z" } }, CancellationToken.None);

        result.Success.Should().BeTrue();
        entity.Text.Should().Be("new");
        entity.Keywords.Should().Equal("z");
        entity.ModifiedByUserId.Should().Be("u1");
        entity.ModifiedByUsername.Should().Be("Alice");
        result.Item.Text.Should().Be("new");
        _repo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Update_DeletedRecord_ReturnsNotFound()
    {
        _repo.Setup(x => x.GetActiveByIdAsync(9, It.IsAny<CancellationToken>())).ReturnsAsync((ProductRecommendation?)null);
        var handler = new UpdateProductRecommendationHandler(_repo.Object, _user.Object);

        var result = await handler.Handle(new UpdateProductRecommendationRequest { Id = 9, Text = "x" }, CancellationToken.None);

        result.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationNotFound);
        result.Params.Should().Contain("id", "9");
    }

    [Fact]
    public async Task Delete_SoftDeletes_SetsDeletedBy()
    {
        var entity = Existing();
        _repo.Setup(x => x.GetActiveByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync(entity);
        var handler = new DeleteProductRecommendationHandler(_repo.Object, _user.Object);

        var result = await handler.Handle(new DeleteProductRecommendationRequest { Id = 5 }, CancellationToken.None);

        result.Success.Should().BeTrue();
        entity.IsDeleted.Should().BeTrue();
        entity.DeletedByUserId.Should().Be("u1");
        _repo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_Missing_ReturnsNotFound()
    {
        _repo.Setup(x => x.GetActiveByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync((ProductRecommendation?)null);
        var handler = new DeleteProductRecommendationHandler(_repo.Object, _user.Object);

        var result = await handler.Handle(new DeleteProductRecommendationRequest { Id = 5 }, CancellationToken.None);

        result.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationNotFound);
    }

    private readonly Mock<IProblemTagVocabulary> _tags = new();

    private GetRecommendationKeywordsHandler CreateKeywordsHandler() =>
        new(_repo.Object, _tags.Object, NullLogger<GetRecommendationKeywordsHandler>.Instance);

    private void SetupKeywords(string? search, params string[] keywords) =>
        _repo.Setup(x => x.GetDistinctKeywordsAsync(search, 20, It.IsAny<CancellationToken>())).ReturnsAsync(keywords);

    private void SetupTags(params string[] tags) =>
        _tags.Setup(x => x.GetProblemTagsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(tags);

    [Fact]
    public async Task GetKeywords_MergesRecommendationKeywordsFirstThenTags()
    {
        SetupKeywords(null, "Atopie");
        SetupTags("akné", "atopie");

        var result = await CreateKeywordsHandler().Handle(new GetRecommendationKeywordsRequest { Search = null }, CancellationToken.None);

        result.Keywords.Should().Equal("Atopie", "akné");
    }

    [Fact]
    public async Task GetKeywords_FiltersTagsBySearchCaseInsensitively()
    {
        SetupKeywords("AKN");
        SetupTags("akné", "ekzém");

        var result = await CreateKeywordsHandler().Handle(new GetRecommendationKeywordsRequest { Search = "AKN" }, CancellationToken.None);

        result.Keywords.Should().Equal("akné");
    }

    [Fact]
    public async Task GetKeywords_CapsAt20()
    {
        SetupKeywords(null, Enumerable.Range(0, 15).Select(i => $"kw{i}").ToArray());
        SetupTags(Enumerable.Range(0, 15).Select(i => $"tag{i}").ToArray());

        var result = await CreateKeywordsHandler().Handle(new GetRecommendationKeywordsRequest { Search = null }, CancellationToken.None);

        result.Keywords.Should().HaveCount(20);
        result.Keywords.Take(15).Should().OnlyContain(k => k.StartsWith("kw"));
    }

    [Fact]
    public async Task GetKeywords_TagSourceFailure_ReturnsRecommendationKeywordsOnly()
    {
        SetupKeywords(null, "Atopie");
        _tags.Setup(x => x.GetProblemTagsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db"));

        var result = await CreateKeywordsHandler().Handle(new GetRecommendationKeywordsRequest { Search = null }, CancellationToken.None);

        result.Keywords.Should().Equal("Atopie");
    }

    [Fact]
    public async Task AnyWrite_Unauthenticated_Returns4106()
    {
        Logout();
        var create = await new CreateProductRecommendationHandler(_repo.Object, _resolver, _user.Object)
            .Handle(new CreateProductRecommendationRequest { ProductCode = "AKL001030", Text = "x" }, CancellationToken.None);
        var update = await new UpdateProductRecommendationHandler(_repo.Object, _user.Object)
            .Handle(new UpdateProductRecommendationRequest { Id = 1, Text = "x" }, CancellationToken.None);
        var delete = await new DeleteProductRecommendationHandler(_repo.Object, _user.Object)
            .Handle(new DeleteProductRecommendationRequest { Id = 1 }, CancellationToken.None);

        create.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationUnauthorized);
        update.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationUnauthorized);
        delete.ErrorCode.Should().Be(ErrorCodes.ProductRecommendationUnauthorized);
        _repo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
