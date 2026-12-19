using Anela.Heblo.Application.Features.CatalogDocuments.Contracts;
using Anela.Heblo.Application.Features.CatalogDocuments.Infrastructure;
using Anela.Heblo.Application.Features.CatalogDocuments.Services;
using Anela.Heblo.Application.Features.CatalogDocuments.UseCases.UploadPifDocument;
using Anela.Heblo.Application.Shared;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Anela.Heblo.Tests.Application.CatalogDocuments;

public class UploadPifDocumentHandlerTests
{
    private readonly Mock<ICatalogDocumentsStorage> _storageMock = new();

    private static IOptions<CatalogDocumentsOptions> Options() =>
        Microsoft.Extensions.Options.Options.Create(new CatalogDocumentsOptions
        {
            Materials = new CatalogDocumentsDriveOptions { DriveId = "mat-drive", BasePath = "/Materials/Documents" },
            PIF = new CatalogDocumentsDriveOptions { DriveId = "pif-drive", BasePath = "/PIF/Documents" }
        });

    private UploadPifDocumentHandler CreateSut() =>
        new(_storageMock.Object, Options(), NullLogger<UploadPifDocumentHandler>.Instance);

    private static UploadPifDocumentRequest CreateRequest(string productCode = "AKL001030") => new()
    {
        ProductCode = productCode,
        OriginalFilename = "pif.pdf",
        ContentType = "application/pdf",
        SizeBytes = 2048,
        FileStream = Stream.Null,
    };

    [Fact]
    public async Task Handle_ReturnsFolderNotFoundError_AndDoesNotUpload_WhenFolderMissing()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.NotFound });

        // Act
        var result = await CreateSut().Handle(CreateRequest(), CancellationToken.None);

        // Assert
        result.Success.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCodes.CatalogDocumentFolderNotFound);
        result.Params.Should().NotBeNull();
        result.Params!["prefix"].Should().Be("AKL001__");
        result.Params["basePath"].Should().Be("/PIF/Documents");
        result.UploadedFilename.Should().BeEmpty();
        _storageMock.Verify(s => s.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_UploadsToResolvedFolder_AndReturnsUploadedFilename_WhenFolderFound()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync("pif-drive", "/PIF/Documents", "AKL001__", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.Found, FolderId = "folder-1" });
        _storageMock
            .Setup(s => s.UploadFileAsync("pif-drive", "folder-1", "pif.pdf", It.IsAny<Stream>(), "application/pdf", 2048, It.IsAny<CancellationToken>()))
            .ReturnsAsync("pif (1).pdf");

        // Act
        var result = await CreateSut().Handle(CreateRequest(), CancellationToken.None);

        // Assert
        result.Success.Should().BeTrue();
        result.UploadedFilename.Should().Be("pif (1).pdf");
        _storageMock.Verify(s => s.FindFolderAsync(
            "pif-drive", "/PIF/Documents", "AKL001__", true, It.IsAny<CancellationToken>()),
            Times.Once);
        _storageMock.Verify(s => s.UploadFileAsync(
            "pif-drive", "folder-1", "pif.pdf", It.IsAny<Stream>(), "application/pdf", 2048, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_UsesWholeProductCodeAsPrefix_WhenCodeShorterThanSixChars()
    {
        // Arrange
        _storageMock
            .Setup(s => s.FindFolderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.Found, FolderId = "folder-2" });
        _storageMock
            .Setup(s => s.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("pif.pdf");

        // Act
        await CreateSut().Handle(CreateRequest("AB1"), CancellationToken.None);

        // Assert
        _storageMock.Verify(s => s.FindFolderAsync(
            "pif-drive", "/PIF/Documents", "AB1__", true, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_PropagatesException_WhenUploadFails()
    {
        // Arrange — handler has no error handling around the upload, so the exception must surface to the caller
        _storageMock
            .Setup(s => s.FindFolderAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FolderSearchResult { Status = FolderStatus.Found, FolderId = "folder-1" });
        _storageMock
            .Setup(s => s.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Graph upload failed"));

        // Act
        var act = () => CreateSut().Handle(CreateRequest(), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Graph upload failed");
    }
}
