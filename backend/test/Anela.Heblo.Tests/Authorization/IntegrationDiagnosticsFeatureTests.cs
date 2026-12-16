using System.Text.Json;
using Anela.Heblo.Domain.Features.Authorization;
using FluentAssertions;
using Xunit;

namespace Anela.Heblo.Tests.Authorization;

public class IntegrationDiagnosticsFeatureTests
{
    [Fact]
    public void Feature_IsReadOnlyWithCzechLabel()
    {
        var definition = AccessMatrix.Features.Single(f => f.Key == Feature.Admin_IntegrationDiagnostics);

        definition.Label.Should().Be("Diagnostika integrací");
        definition.HasWrite.Should().BeFalse();
        definition.HasAdmin.Should().BeFalse();
    }

    [Fact]
    public void Feature_MapsToStableRoleString_AndIsInAllRoleValues()
    {
        AccessRoles.For(Feature.Admin_IntegrationDiagnostics, AccessLevel.Read)
            .Should().Be("admin.integration_diagnostics.read");
        AccessRoles.AdminIntegrationDiagnosticsRead.Should().Be("admin.integration_diagnostics.read");
        AccessMatrix.AllRoleValues().Should().Contain("admin.integration_diagnostics.read");
    }

    [Fact]
    public void SeedGroups_GrantTheRoleToSpravceOnly()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "access-matrix.json"));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        var holders = doc.RootElement.GetProperty("seedGroups").EnumerateArray()
            .Where(g => g.GetProperty("roles").EnumerateArray().Any(r => r.GetString() == "admin.integration_diagnostics.read"))
            .Select(g => g.GetProperty("name").GetString())
            .ToList();

        holders.Should().Equal("Spravce");
    }
}
