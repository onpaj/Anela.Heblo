using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Anela.Heblo.Tests.Common;
using FluentAssertions;

namespace Anela.Heblo.Tests.MCP;

/// <summary>
/// Integration tests for the stateless MCP HTTP transport (#4591).
/// Session-less non-initialize POSTs must be accepted instead of rejected with 400.
/// </summary>
[Collection("WebApp")]
public class McpStatelessTransportTests : IClassFixture<HebloWebApplicationFactory>
{
    private readonly HttpClient _client;

    public McpStatelessTransportTests(HebloWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("tools/list")]
    [InlineData("ping")]
    public async Task SessionlessPost_WithoutMcpSessionId_Returns200(string method)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"}}",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK,
            because: "the transport is stateless, so no Mcp-Session-Id is required");
    }
}
