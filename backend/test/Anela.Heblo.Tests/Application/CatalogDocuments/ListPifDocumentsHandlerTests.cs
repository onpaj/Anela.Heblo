using Anela.Heblo.Application.Features.CatalogDocuments.Contracts;
using Anela.Heblo.Application.Features.CatalogDocuments.Infrastructure;
using Anela.Heblo.Application.Features.CatalogDocuments.Services;
using Anela.Heblo.Application.Features.CatalogDocuments.UseCases.ListPifDocuments;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Application.CatalogDocuments;

public class ListPifDocumentsHandlerTests
{
    private readonly Mock<ICatalogDocumentsStorage> _storageMock = new();

    private static IOptions<CatalogDocumentsOptions> Options() =>
        Microsoft.Extensions.Options.Options.Create(new CatalogDocumentsOptions
        {
            Materials = new CatalogDocumentsDriveOptions
            {
                DriveId = "drive-id",
                BasePath = "/Materials/Documents"
            },
            PIF = new CatalogDocumentsDriveOptions
            {
                DriveId = "drive-id-pif",
                BasePath = "/PIF/Documents"
            }
        });

    private ListPifDocumentsHandler CreateSut() =>
        new(_storageMock.Object, Options(), NullLogger<ListPifDocumentsHandler>.Instance);

    [Fact]
    public async Task Handle_ReturnsFiles_WhenFolderFound()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync("drive-id-pif", "/PIF/Documents", "AKL001__", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.Found, FolderId = "folder-pif-1" });

        var files = new List<CatalogDocumentDto>
        {
            new() { Name = "PIF_AKL001.pdf", WebUrl = "https://sp.example.com/pif.pdf", SizeBytes = 2048 }
        };
        _storageMock
            .Setup(s => s.ListFilesAsync("drive-id-pif", "folder-pif-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(files);

        // Act
        var result = await CreateSut().Handle(
            new ListPifDocumentsRequest { ProductCode = "AKL001030" }, CancellationToken.None);

        // Assert
        result.FolderStatus.Should().Be(FolderStatus.Found);
        result.ExpectedPrefix.Should().Be("AKL001__");
        result.BasePath.Should().Be("/PIF/Documents");
        result.Files.Should().ContainSingle()
            .Which.Name.Should().Be("PIF_AKL001.pdf");
        result.Success.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_ReturnsEmptyFilesAndNotFound_WhenFolderNotFound()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.NotFound });

        // Act
        var result = await CreateSut().Handle(
            new ListPifDocumentsRequest { ProductCode = "AKL001030" }, CancellationToken.None);

        // Assert
        result.FolderStatus.Should().Be(FolderStatus.NotFound);
        result.ExpectedPrefix.Should().Be("AKL001__");
        result.BasePath.Should().Be("/PIF/Documents");
        result.Files.Should().NotBeNull().And.BeEmpty();
        result.Success.Should().BeTrue();
        _storageMock.Verify(
            s => s.ListFilesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ReturnsEmptyFilesAndMultipleMatches_WhenStorageReturnsMultipleMatches()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.MultipleMatches, FolderId = "ignored" });

        // Act
        var result = await CreateSut().Handle(
            new ListPifDocumentsRequest { ProductCode = "AKL001030" }, CancellationToken.None);

        // Assert
        result.FolderStatus.Should().Be(FolderStatus.MultipleMatches);
        result.ExpectedPrefix.Should().Be("AKL001__");
        result.Files.Should().NotBeNull().And.BeEmpty();
        _storageMock.Verify(
            s => s.ListFilesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_PassesPifDriveBasePathShortPrefixAndAllowMultiple()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.NotFound });

        // Act
        await CreateSut().Handle(new ListPifDocumentsRequest { ProductCode = "ABC" }, CancellationToken.None);

        // Assert — short codes are used whole; PIF lookup always allows multiple matches
        _storageMock.Verify(s => s.FindFolderAsync(
            "drive-id-pif", "/PIF/Documents", "ABC__", true, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
