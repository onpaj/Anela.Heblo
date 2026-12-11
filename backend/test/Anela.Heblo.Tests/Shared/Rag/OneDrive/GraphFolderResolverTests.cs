using System.Net;
using System.Text;
using System.Text.Json;
using Anela.Heblo.Application.Shared.Rag.OneDrive;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Anela.Heblo.Tests.Shared.Rag.OneDrive;

public class GraphFolderResolverTests
{
    private const string DriveId = "drive-1";
    private const string Token = "fake-token";
    private const string DriveBase = "https://graph.microsoft.com/v1.0/drives/drive-1";
    private const string RootUrl = DriveBase + "/root";

    private readonly RecordingHandler _handler = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private GraphFolderResolver CreateResolver() =>
        new(new HttpClient(_handler), Token, _cache, NullLogger.Instance);

    private static string PathUrl(string path) => $"{DriveBase}/root:/{path}:";

    private static string ChildrenUrl(string parentId) => $"{DriveBase}/items/{parentId}/children";

    private static HttpResponseMessage Item(string id) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"id":"{{id}}","name":"n"}""", Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    [Fact]
    public async Task GetOrCreateFolderIdAsync_ReturnsExistingId_WhenFolderExists()
    {
        _handler.On(HttpMethod.Get, PathUrl("Docs"), Item("existing-id"));

        var id = await CreateResolver().GetOrCreateFolderIdAsync(DriveId, "Docs", CancellationToken.None);

        Assert.Equal("existing-id", id);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal("Bearer", request.AuthScheme);
        Assert.Equal(Token, request.AuthToken);
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_FlatName_CreatesFolderUnderDriveRoot()
    {
        _handler.On(HttpMethod.Get, PathUrl("Docs"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, RootUrl, Item("root-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("root-id"), Item("docs-id"));

        var id = await CreateResolver().GetOrCreateFolderIdAsync(DriveId, "Docs", CancellationToken.None);

        Assert.Equal("docs-id", id);
        Assert.Equal(
            new[]
            {
                $"GET {PathUrl("Docs")}",
                $"GET {RootUrl}",
                $"POST {ChildrenUrl("root-id")}",
            },
            _handler.Calls);
        AssertCreateBody(_handler.Requests[2], "Docs");
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_LeadingSlash_CreatesFolderUnderDriveRoot()
    {
        _handler.On(HttpMethod.Get, PathUrl("Docs"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, RootUrl, Item("root-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("root-id"), Item("docs-id"));

        var id = await CreateResolver().GetOrCreateFolderIdAsync(DriveId, "/Docs", CancellationToken.None);

        Assert.Equal("docs-id", id);
        Assert.Equal(
            new[]
            {
                $"GET {PathUrl("Docs")}",
                $"GET {RootUrl}",
                $"POST {ChildrenUrl("root-id")}",
            },
            _handler.Calls);
        AssertCreateBody(_handler.Requests[2], "Docs");
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_DeepPath_RecursivelyCreatesMissingAncestors()
    {
        _handler.On(HttpMethod.Get, PathUrl("a/b/c"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, PathUrl("a/b"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, PathUrl("a"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, RootUrl, Item("root-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("root-id"), Item("a-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("a-id"), Item("b-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("b-id"), Item("c-id"));

        var id = await CreateResolver().GetOrCreateFolderIdAsync(DriveId, "a/b/c", CancellationToken.None);

        Assert.Equal("c-id", id);
        Assert.Equal(
            new[]
            {
                $"GET {PathUrl("a/b/c")}",
                $"GET {PathUrl("a/b")}",
                $"GET {PathUrl("a")}",
                $"GET {RootUrl}",
                $"POST {ChildrenUrl("root-id")}",
                $"POST {ChildrenUrl("a-id")}",
                $"POST {ChildrenUrl("b-id")}",
            },
            _handler.Calls);
        AssertCreateBody(_handler.Requests[4], "a");
        AssertCreateBody(_handler.Requests[5], "b");
        AssertCreateBody(_handler.Requests[6], "c");
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_DeepPath_CreatesUnderExistingParentWithoutRootLookup()
    {
        _handler.On(HttpMethod.Get, PathUrl("a/b/c"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, PathUrl("a/b"), Item("b-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("b-id"), Item("c-id"));

        var id = await CreateResolver().GetOrCreateFolderIdAsync(DriveId, "a/b/c", CancellationToken.None);

        Assert.Equal("c-id", id);
        Assert.Equal(
            new[]
            {
                $"GET {PathUrl("a/b/c")}",
                $"GET {PathUrl("a/b")}",
                $"POST {ChildrenUrl("b-id")}",
            },
            _handler.Calls);
        AssertCreateBody(_handler.Requests[2], "c");
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetOrCreateFolderIdAsync_NonNotFoundErrorOnGet_ThrowsWithoutCreating(HttpStatusCode status)
    {
        _handler.On(HttpMethod.Get, PathUrl("Docs"), Status(status));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => CreateResolver().GetOrCreateFolderIdAsync(DriveId, "Docs", CancellationToken.None));

        Assert.Equal(status, ex.StatusCode);
        Assert.Equal(new[] { $"GET {PathUrl("Docs")}" }, _handler.Calls);
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_CreateFails_ThrowsAndDoesNotCache()
    {
        _handler.On(HttpMethod.Get, PathUrl("Docs"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, RootUrl, Item("root-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("root-id"), Status(HttpStatusCode.Conflict));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => CreateResolver().GetOrCreateFolderIdAsync(DriveId, "Docs", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        Assert.False(_cache.TryGetValue($"graph:folder-id:{DriveId}:Docs", out _));
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_SecondCallForSamePath_IsServedFromCache()
    {
        _handler.On(HttpMethod.Get, PathUrl("Docs"), Item("docs-id"));
        var resolver = CreateResolver();

        var first = await resolver.GetOrCreateFolderIdAsync(DriveId, "Docs", CancellationToken.None);
        var second = await resolver.GetOrCreateFolderIdAsync(DriveId, "Docs", CancellationToken.None);

        Assert.Equal("docs-id", first);
        Assert.Equal("docs-id", second);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task GetOrCreateFolderIdAsync_RootId_IsCachedAcrossFolders()
    {
        _handler.On(HttpMethod.Get, PathUrl("One"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, PathUrl("Two"), Status(HttpStatusCode.NotFound));
        _handler.On(HttpMethod.Get, RootUrl, Item("root-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("root-id"), Item("one-id"));
        _handler.On(HttpMethod.Post, ChildrenUrl("root-id"), Item("two-id"));
        var resolver = CreateResolver();

        var one = await resolver.GetOrCreateFolderIdAsync(DriveId, "One", CancellationToken.None);
        var two = await resolver.GetOrCreateFolderIdAsync(DriveId, "Two", CancellationToken.None);

        Assert.Equal("one-id", one);
        Assert.Equal("two-id", two);
        Assert.Single(_handler.Calls, c => c == $"GET {RootUrl}");
    }

    private static void AssertCreateBody(RecordedRequest request, string expectedName)
    {
        Assert.NotNull(request.Body);
        using var doc = JsonDocument.Parse(request.Body!);
        Assert.Equal(expectedName, doc.RootElement.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("folder").ValueKind);
    }

    private sealed record RecordedRequest(HttpMethod Method, string Url, string? AuthScheme, string? AuthToken, string? Body);

    /// <summary>Returns queued responses per (method, url) and records every request in order.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Queue<HttpResponseMessage>> _routes = new();

        public List<RecordedRequest> Requests { get; } = new();

        public IEnumerable<string> Calls => Requests.Select(r => $"{r.Method} {r.Url}");

        public void On(HttpMethod method, string url, HttpResponseMessage response)
        {
            var key = $"{method} {url}";
            if (!_routes.TryGetValue(key, out var queue))
                _routes[key] = queue = new Queue<HttpResponseMessage>();
            queue.Enqueue(response);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(new RecordedRequest(
                request.Method,
                url,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                body));

            var key = $"{request.Method} {url}";
            if (_routes.TryGetValue(key, out var queue) && queue.Count > 0)
                return queue.Dequeue();

            throw new InvalidOperationException($"Unexpected request: {key}");
        }
    }
}
