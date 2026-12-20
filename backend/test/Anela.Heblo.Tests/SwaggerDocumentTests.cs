using Anela.Heblo.Tests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;

namespace Anela.Heblo.Tests;

/// <summary>
/// Guards the Swashbuckle document generation (issue #4749): two DTOs with the same class name
/// in different namespaces produce a schemaId collision, which makes /swagger/v1/swagger.json return 500.
/// </summary>
[Collection("WebApp")]
public class SwaggerDocumentTests : IClassFixture<HebloWebApplicationFactory>
{
    private readonly HebloWebApplicationFactory _factory;

    public SwaggerDocumentTests(HebloWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void GetSwagger_V1_Generates_Document_Without_SchemaId_Collisions()
    {
        using var scope = _factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>();

        var document = provider.GetSwagger("v1");

        document.Paths.Should().ContainKey("/api/lots");
        document.Components.Schemas.Should().ContainKey("LotDto");
        document.Components.Schemas.Should().ContainKey("InventoryLotDto");
    }
}
