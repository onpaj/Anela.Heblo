using Anela.Heblo.API.MCP.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.AspNetCore;

namespace Anela.Heblo.API.MCP;

/// <summary>
/// Dependency injection module for MCP server configuration.
/// Registers MCP server with official ModelContextProtocol.AspNetCore SDK and all tool classes.
/// </summary>
public static class McpModule
{
    public static IServiceCollection AddMcpServices(this IServiceCollection services)
    {
        services.AddMcpServer()
            // Stateless: every POST is self-contained, no Mcp-Session-Id required (#4591).
            // Clients such as Claude agent SDK send non-initialize POSTs without a session id.
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<CatalogMcpTools>()
            .WithTools<ManufactureOrderMcpTools>()
            .WithTools<ManufactureBatchMcpTools>()
            .WithTools<KnowledgeBaseTools>()
            .WithTools<LeafletTools>()
            .WithTools<UserManagementMcpTools>()
            .WithTools<MeetingTasksMcpTools>()
            .WithTools<PricingSimulatorMcpTools>()
            .WithTools<ProcessDocsMcpTools>()
            .WithTools<ReportingMcpTools>()
            .WithTools<MarketingAdsMcpTools>()
            .WithTools<CustomerOrdersMcpTools>();

        return services;
    }
}
