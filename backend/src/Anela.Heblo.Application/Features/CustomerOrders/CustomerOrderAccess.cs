using Anela.Heblo.Domain.Features.Authorization;
using Anela.Heblo.Domain.Features.Users;

namespace Anela.Heblo.Application.Features.CustomerOrders;

/// <summary>The single permission rule for customer order lookups, checked by every handler.</summary>
public static class CustomerOrderAccess
{
    public static readonly string RequiredRole = AccessRoles.For(Feature.Customer_Orders, AccessLevel.Read);

    public static bool CanRead(ICurrentUserService user) => user.IsInRole(RequiredRole);

    public static Dictionary<string, string> ForbiddenParams() => new() { ["RequiredRole"] = RequiredRole };
}
