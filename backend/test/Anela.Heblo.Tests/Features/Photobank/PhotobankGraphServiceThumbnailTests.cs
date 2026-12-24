using System.Net;
using System.Net.Http.Headers;
using Anela.Heblo.Adapters.Microsoft365.Photobank;
using Anela.Heblo.Application.Features.Photobank.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Web;
using Moq;
using Moq.Protected;
using Xunit;

namespace Anela.Heblo.Tests.Features.Photobank;

public sealed class PhotobankGraphServiceThumbnailTests
{
    private const string DriveId = "drive-abc";
    private const string FileId = "file-xyz";

    private static PhotobankGraphService CreateService(
        Mock<HttpMessageHandler> handlerMock,
        Mock<ITokenAcquisition> tokenMock,
        ILogger<PhotobankGraphService>? logger = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        tokenMock
            .Setup(t => t.GetAccessTokenForAppAsync(It.IsAny<string>(), null, null))
            .ReturnsAsync("test-token");

        var httpClient = new HttpClient(handlerMock.Object)
        {
            BaseAddress = new Uri("https://graph.microsoft.com/")
        };

        var factoryMock = new Mock<IHttpClientFactory>();
        factoryMock
            .Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(httpClient);

        return new PhotobankGraphService(
            tokenMock.Object,
            factoryMock.Object,
            logger ?? NullLogger<PhotobankGraphService>.Instance,
            delay ?? ((_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsSuccess_WhenGraphReturns200()
    {
        // Arrange
        var imageBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }; // minimal JPEG header bytes
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(imageBytes)
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        response.Content.Headers.ContentLength = imageBytes.Length;

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(response);

        var service = CreateService(handlerMock, tokenMock);

        // Act
        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        // Assert
        var ok = result.Should().BeOfType<GetThumbnailResult.Success>().Subject;
        ok.Thumbnail.ContentType.Should().Be("image/jpeg");
        ok.Thumbnail.ContentLength.Should().Be(imageBytes.Length);
        ok.Thumbnail.Content.Should().NotBeNull();
    }

    [Theory]
    [InlineData(ThumbnailSize.Medium, "thumbnails/0/medium/content")]
    [InlineData(ThumbnailSize.Large, "thumbnails/0/large/content")]
    public async Task GetThumbnailAsync_BuildsCorrectUrl(ThumbnailSize size, string expectedSegment)
    {
        // Arrange
        HttpRequestMessage? capturedRequest = null;
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Callback<HttpRequestMessage, CancellationToken>((req, _) => capturedRequest = req)
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([])
            });

        var service = CreateService(handlerMock, tokenMock);

        // Act
        await service.GetThumbnailAsync(DriveId, FileId, size);

        // Assert
        capturedRequest.Should().NotBeNull();
        capturedRequest!.RequestUri!.ToString().Should().Contain(expectedSegment);
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsNotFound_WhenGraphReturns404()
    {
        // Arrange
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.NotFound));

        var service = CreateService(handlerMock, tokenMock);

        // Act
        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        // Assert
        result.Should().BeOfType<GetThumbnailResult.NotFound>();
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsNotFound_WhenGraphReturns406()
    {
        // Arrange
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.NotAcceptable));

        var service = CreateService(handlerMock, tokenMock);

        // Act
        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        // Assert
        result.Should().BeOfType<GetThumbnailResult.NotFound>();
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsThrottled_WhenGraphReturns429()
    {
        // Arrange
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        var response429 = new HttpResponseMessage((HttpStatusCode)429);
        response429.Headers.Add("Retry-After", "30");

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(response429);

        var service = CreateService(handlerMock, tokenMock);

        // Act
        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        // Assert
        var throttled = result.Should().BeOfType<GetThumbnailResult.Throttled>().Subject;
        throttled.RetryAfter.Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsThrottled_WhenGraphReturns429_WithNoRetryAfterHeader()
    {
        // Arrange
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage((HttpStatusCode)429));

        var service = CreateService(handlerMock, tokenMock);

        // Act
        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        // Assert
        var throttled = result.Should().BeOfType<GetThumbnailResult.Throttled>().Subject;
        throttled.RetryAfter.Should().BeNull();
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsUpstreamError_WhenGraphReturns500()
    {
        // Arrange
        var handlerMock = new Mock<HttpMessageHandler>();
        var tokenMock = new Mock<ITokenAcquisition>();

        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var service = CreateService(handlerMock, tokenMock);

        // Act
        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        // Assert
        result.Should().BeOfType<GetThumbnailResult.UpstreamError>();
    }

    private static Mock<HttpMessageHandler> SequenceHandler(Func<int, HttpResponseMessage> responseForCall, out Func<int> callCount)
    {
        var calls = 0;
        var handlerMock = new Mock<HttpMessageHandler>();
        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns(() => Task.FromResult(responseForCall(Interlocked.Increment(ref calls))));
        callCount = () => calls;
        return handlerMock;
    }

    private static HttpResponseMessage Throttle(string? retryAfter)
    {
        var r = new HttpResponseMessage((HttpStatusCode)429);
        if (retryAfter != null)
            r.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        return r;
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(new byte[] { 1, 2, 3 })
    };

    private sealed class ListLogger : ILogger<PhotobankGraphService>
    {
        public List<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Messages) Messages.Add($"{logLevel}: {formatter(state, exception)}");
        }
    }

    [Fact]
    public async Task GetThumbnailAsync_Retries429ThenReturnsThumbnail_HonouringDeltaRetryAfter()
    {
        var handler = SequenceHandler(n => n == 1 ? Throttle("2") : Ok(), out var calls);
        var delays = new List<TimeSpan>();
        var service = CreateService(handler, new Mock<ITokenAcquisition>(), delay: (d, _) => { delays.Add(d); return Task.CompletedTask; });

        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        result.Should().BeOfType<GetThumbnailResult.Success>();
        calls().Should().Be(2);
        delays.Should().ContainSingle().Which.Should().Be(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task GetThumbnailAsync_Retries429_HonouringHttpDateRetryAfter()
    {
        var date = DateTimeOffset.UtcNow.AddSeconds(3).ToString("R");
        var handler = SequenceHandler(n => n == 1 ? Throttle(date) : Ok(), out _);
        var delays = new List<TimeSpan>();
        var service = CreateService(handler, new Mock<ITokenAcquisition>(), delay: (d, _) => { delays.Add(d); return Task.CompletedTask; });

        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        result.Should().BeOfType<GetThumbnailResult.Success>();
        var d = delays.Should().ContainSingle().Subject;
        d.Should().BeGreaterThan(TimeSpan.FromSeconds(1)).And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task GetThumbnailAsync_CapsRetryDelay()
    {
        var handler = SequenceHandler(n => n == 1 ? Throttle("120") : Ok(), out _);
        var delays = new List<TimeSpan>();
        var service = CreateService(handler, new Mock<ITokenAcquisition>(), delay: (d, _) => { delays.Add(d); return Task.CompletedTask; });

        await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        delays.Should().ContainSingle().Which.Should().Be(PhotobankGraphService.MaxRetryDelay);
    }

    [Fact]
    public async Task GetThumbnailAsync_UsesDefaultDelay_WhenRetryAfterAbsent()
    {
        var handler = SequenceHandler(n => n == 1 ? Throttle(null) : Ok(), out _);
        var delays = new List<TimeSpan>();
        var service = CreateService(handler, new Mock<ITokenAcquisition>(), delay: (d, _) => { delays.Add(d); return Task.CompletedTask; });

        await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        delays.Should().ContainSingle().Which.Should().Be(PhotobankGraphService.DefaultRetryDelay);
    }

    [Fact]
    public async Task GetThumbnailAsync_ReturnsThrottled_WhenRepeated429ExceedsRetryBound()
    {
        var handler = SequenceHandler(_ => Throttle("1"), out var calls);
        var service = CreateService(handler, new Mock<ITokenAcquisition>());

        var result = await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        result.Should().BeOfType<GetThumbnailResult.Throttled>().Which.RetryAfter.Should().Be(TimeSpan.FromSeconds(1));
        calls().Should().Be(PhotobankGraphService.MaxThumbnailRetries + 1);
    }

    [Theory]
    [InlineData("30", "30")]
    [InlineData(null, "<absent>")]
    public async Task GetThumbnailAsync_LogsRawRetryAfterOrAbsence_WhenThrottled(string? header, string expectedInLog)
    {
        var handler = SequenceHandler(_ => Throttle(header), out _);
        var logger = new ListLogger();
        var service = CreateService(handler, new Mock<ITokenAcquisition>(), logger);

        await service.GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);

        logger.Messages.Should().Contain(m => m.Contains($"Retry-After header: {expectedInLog},"));
    }

    [Fact]
    public async Task GetThumbnailAsync_NeverExceedsConcurrencyLimit_AcrossServiceInstances()
    {
        var current = 0;
        var max = 0;
        var handlerMock = new Mock<HttpMessageHandler>();
        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns(async () =>
            {
                var now = Interlocked.Increment(ref current);
                int seen;
                while ((seen = Volatile.Read(ref max)) < now && Interlocked.CompareExchange(ref max, now, seen) != seen) { }
                await Task.Delay(30);
                Interlocked.Decrement(ref current);
                return Ok();
            });

        var tasks = Enumerable.Range(0, PhotobankGraphService.MaxConcurrentThumbnailRequests * 4)
            .Select(_ => CreateService(handlerMock, new Mock<ITokenAcquisition>())
                .GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium))
            .ToArray();
        await Task.WhenAll(tasks);

        max.Should().BeGreaterThan(1);
        max.Should().BeLessThanOrEqualTo(PhotobankGraphService.MaxConcurrentThumbnailRequests);
    }

    [Fact]
    public async Task GetThumbnailAsync_ReleasesPermitWhileWaitingToRetry()
    {
        var limit = PhotobankGraphService.MaxConcurrentThumbnailRequests;
        // The first `limit` calls are throttled, every later call succeeds.
        var handler = SequenceHandler(n => n <= limit ? Throttle("1") : Ok(), out var calls);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task BlockingDelay(TimeSpan _, CancellationToken __) => release.Task;

        var waiting = Enumerable.Range(0, limit)
            .Select(_ => CreateService(handler, new Mock<ITokenAcquisition>(), delay: BlockingDelay)
                .GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium))
            .ToArray();

        // Wait until every throttled request has been answered and is sitting in its retry delay.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (calls() < limit && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        calls().Should().Be(limit);

        // A request from another scoped instance must still get through while the others wait.
        var other = CreateService(handler, new Mock<ITokenAcquisition>())
            .GetThumbnailAsync(DriveId, FileId, ThumbnailSize.Medium);
        var finished = await Task.WhenAny(other, Task.Delay(TimeSpan.FromSeconds(5)));
        finished.Should().BeSameAs(other, "the permit must be released while a throttled request waits to retry");
        (await other).Should().BeOfType<GetThumbnailResult.Success>();

        release.SetResult();
        var results = await Task.WhenAll(waiting);
        results.Should().AllBeOfType<GetThumbnailResult.Success>();
    }
}
