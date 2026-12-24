using System.Diagnostics;
using System.Text.Json;

namespace Anela.Heblo.API.MCP;

/// <summary>
/// Middleware that mitigates scanner/probe traffic on the MCP endpoint and logs
/// structured diagnostics when GET /mcp returns 400.
///
/// Two behaviours:
/// 1. Short-circuit to 404 for GET /mcp requests that lack the required
///    "Accept: text/event-stream" or "Accept: application/json" header.
///    This reduces noise from generic crawlers and avoids leaking that an MCP
///    endpoint exists (issue #593 — suggested action 2).
/// 2. After passing through the pipeline, if a well-formed request still gets
///    a 400, log User-Agent, Accept, and Origin so we can identify the client
///    (issue #593 — suggested action 1).
/// Additionally, if the downstream pipeline throws, a structured warning with
/// the exception type is logged and the exception is rethrown unchanged
/// (issue #4082). The one exception is a JsonException on POST /mcp before the
/// response has started (empty, non-JSON or truncated body): it is answered
/// with a 400 JSON-RPC parse error (-32700) instead of being rethrown (issue #4830).
/// </summary>
public class McpBadRequestMiddleware
{
    // MCP Streamable HTTP transport accepts either SSE or plain JSON responses.
    private static readonly string[] ValidMcpAcceptValues =
    [
        "text/event-stream",
        "application/json",
    ];

    private static readonly EventId GetBadRequestEvent = new(5931, "McpBadRequest");
    private static readonly EventId PostBadRequestEvent = new(5932, "McpBadRequest");
    private static readonly EventId RequestExceptionEvent = new(5933, "McpRequestException");

    private const string ParseErrorResponse =
        "{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}";

    private readonly RequestDelegate _next;
    private readonly ILogger<McpBadRequestMiddleware> _logger;

    public McpBadRequestMiddleware(RequestDelegate next, ILogger<McpBadRequestMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsMcpPostRequest(context))
        {
            await HandlePostAsync(context);
            return;
        }

        if (!IsMcpGetRequest(context))
        {
            await _next(context);
            return;
        }

        var getStart = Stopwatch.GetTimestamp();

        // Short-circuit probes/scanners that don't send a valid MCP Accept header.
        // Returning 404 instead of 400 avoids advertising that an MCP endpoint exists.
        if (!HasValidMcpAcceptHeader(context))
        {
            var userAgent = context.Request.Headers.UserAgent.FirstOrDefault() ?? "unknown";
            var acceptHeader = context.Request.Headers.Accept.ToString();
            var origin = context.Request.Headers.Origin.FirstOrDefault() ?? "none";

            _logger.LogInformation(
                "MCP probe blocked (missing valid Accept header) — returning 404. " +
                "UserAgent: {UserAgent}, Accept: {Accept}, Origin: {Origin}",
                userAgent,
                acceptHeader,
                origin);

            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await InvokeNextLoggingExceptionsAsync(context, getStart);

        // Log structured diagnostics for well-formed requests that still get 400.
        if (context.Response.StatusCode == StatusCodes.Status400BadRequest)
        {
            LogBadMcpRequest(context, GetBadRequestEvent, Stopwatch.GetElapsedTime(getStart).TotalMilliseconds);
        }
    }

    private async Task InvokeNextLoggingExceptionsAsync(HttpContext context, long startTimestamp)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested))
        {
            LogMcpRequestException(context, ex.GetType().Name, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
            throw;
        }
    }

    private void LogMcpRequestException(HttpContext ctx, string exceptionType, double elapsedMs)
    {
        var req = ctx.Request;
        var sessionIdRaw = req.Headers["Mcp-Session-Id"].ToString();
        var sessionIdPresent = !string.IsNullOrEmpty(sessionIdRaw);
        var path = (req.Path.Value ?? string.Empty) + (req.QueryString.Value ?? string.Empty);

        _logger.Log(
            LogLevel.Warning,
            RequestExceptionEvent,
            "MCP request threw: HTTPMethod={HTTPMethod} Path={Path} ExceptionType={ExceptionType} UserAgent={UserAgent} Origin={Origin} Accept={Accept} ContentType={ContentType} McpSessionIdPresent={McpSessionIdPresent} McpSessionIdPrefix={McpSessionIdPrefix} RemoteIp={RemoteIp} ElapsedMs={ElapsedMs}",
            req.Method,
            path,
            exceptionType,
            req.Headers.UserAgent.Count > 0 ? req.Headers.UserAgent.ToString() : "(missing)",
            req.Headers.Origin.Count > 0 ? req.Headers.Origin.ToString() : "(missing)",
            req.Headers.Accept.Count > 0 ? req.Headers.Accept.ToString() : "(missing)",
            req.Headers.ContentType.Count > 0 ? req.Headers.ContentType.ToString() : "(missing)",
            sessionIdPresent,
            McpTelemetryHelpers.TruncateSessionId(sessionIdRaw),
            ctx.Connection.RemoteIpAddress?.ToString() ?? "(unknown)",
            elapsedMs);
    }

    private void LogBadMcpRequest(HttpContext ctx, EventId eventId, double elapsedMs, string? rpcMethod = null)
    {
        var req = ctx.Request;
        var sessionIdRaw = req.Headers["Mcp-Session-Id"].ToString();
        var sessionIdPresent = !string.IsNullOrEmpty(sessionIdRaw);
        var path = (req.Path.Value ?? string.Empty) + (req.QueryString.Value ?? string.Empty);

        _logger.Log(
            LogLevel.Warning,
            eventId,
            "MCP bad request: HTTPMethod={HTTPMethod} Path={Path} StatusCode={StatusCode} UserAgent={UserAgent} Origin={Origin} Accept={Accept} ContentType={ContentType} McpSessionIdPresent={McpSessionIdPresent} McpSessionIdPrefix={McpSessionIdPrefix} RemoteIp={RemoteIp} ElapsedMs={ElapsedMs} JsonRpcMethod={JsonRpcMethod}",
            req.Method,
            path,
            ctx.Response.StatusCode,
            req.Headers.UserAgent.Count > 0 ? req.Headers.UserAgent.ToString() : "(missing)",
            req.Headers.Origin.Count > 0 ? req.Headers.Origin.ToString() : "(missing)",
            req.Headers.Accept.Count > 0 ? req.Headers.Accept.ToString() : "(missing)",
            req.Headers.ContentType.Count > 0 ? req.Headers.ContentType.ToString() : "(missing)",
            sessionIdPresent,
            McpTelemetryHelpers.TruncateSessionId(sessionIdRaw),
            ctx.Connection.RemoteIpAddress?.ToString() ?? "(unknown)",
            elapsedMs,
            rpcMethod ?? "(unknown)");
    }

    private static bool IsMcpGetRequest(HttpContext context)
        => context.Request.Method == HttpMethods.Get
           && context.Request.Path.StartsWithSegments("/mcp");

    private static bool IsMcpPostRequest(HttpContext context)
        => context.Request.Method == HttpMethods.Post
           && context.Request.Path.StartsWithSegments("/mcp");

    private async Task HandlePostAsync(HttpContext context)
    {
        var start = Stopwatch.GetTimestamp();

        // Buffer the body so the JSON-RPC method can be read for diagnostics after a 400
        // while still letting the MCP SDK read the request normally.
        context.Request.EnableBuffering();

        try
        {
            await _next(context);
        }
        catch (JsonException) when (!context.Response.HasStarted)
        {
            // Empty, non-JSON or truncated request body: the client's fault, not a server error.
            // Respond with a JSON-RPC 2.0 Parse error (-32700, id null) without exception details.
            // The request body is never logged; the 400 is logged below as event 5932.
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(ParseErrorResponse, context.RequestAborted);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && context.RequestAborted.IsCancellationRequested))
        {
            LogMcpRequestException(context, ex.GetType().Name, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            throw;
        }

        // Log structured diagnostics for POST requests that get 400. The 400 may come
        // from the MCP SDK's own validation (left as-is) or from the parse-error
        // handler above; either way the response is not touched here.
        if (context.Response.StatusCode == StatusCodes.Status400BadRequest)
        {
            var rpcMethod = await TryReadJsonRpcMethodAsync(context.Request);
            LogBadMcpRequest(context, PostBadRequestEvent, Stopwatch.GetElapsedTime(start).TotalMilliseconds, rpcMethod);
        }
    }

    private const int MaxBodyBytesForMethodSniff = 64 * 1024;
    private const int MaxLoggedMethodLength = 100;

    /// <summary>
    /// Reads only the JSON-RPC "method" name from the (buffered) request body.
    /// Never logs params/arguments. Returns null if unavailable or unparsable.
    /// </summary>
    internal static async Task<string?> TryReadJsonRpcMethodAsync(HttpRequest request)
    {
        try
        {
            if (!request.Body.CanSeek)
                return null;

            request.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(
                new LimitedStream(request.Body, MaxBodyBytesForMethodSniff));

            string? method = null;
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                method = ReadMethod(doc.RootElement);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                // Batch: use the first element that has a method.
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && ReadMethod(item) is { } m)
                    {
                        method = m;
                        break;
                    }
                }
            }

            return method is null
                ? null
                : (method.Length > MaxLoggedMethodLength ? method[..MaxLoggedMethodLength] : method);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (request.Body.CanSeek)
                request.Body.Position = 0;
        }
    }

    private static string? ReadMethod(JsonElement obj)
        => obj.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
            ? m.GetString()
            : null;

    /// <summary>Read-only wrapper that returns EOF after a maximum number of bytes.</summary>
    private sealed class LimitedStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;

        public LimitedStream(Stream inner, long limit)
        {
            _inner = inner;
            _remaining = limit;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0) return 0;
            var n = _inner.Read(buffer, offset, (int)Math.Min(count, _remaining));
            _remaining -= n;
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_remaining <= 0) return 0;
            var n = await _inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _remaining)], cancellationToken);
            _remaining -= n;
            return n;
        }
    }

    internal static bool HasValidMcpAcceptHeader(HttpContext context)
    {
        var acceptHeader = context.Request.Headers.Accept.ToString();
        if (string.IsNullOrWhiteSpace(acceptHeader))
            return false;

        foreach (var valid in ValidMcpAcceptValues)
        {
            if (acceptHeader.Contains(valid, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
