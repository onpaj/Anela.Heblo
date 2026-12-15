using System.Text.RegularExpressions;

namespace Anela.Heblo.Application.Features.CustomerOrders;

/// <summary>
/// Input rules for customer order lookups. Matching is exact: an e-mail must be one
/// well-formed address with no wildcard characters, and an order number must be a plain code.
/// Anything else is rejected rather than passed on to the store.
/// </summary>
public static partial class CustomerOrderLookupRules
{
    public const int DefaultLimit = 5;
    public const int MaxLimit = 10;

    /// <summary>List pages of 50 scanned per e-mail (at most 200 orders).</summary>
    public const int MaxListPages = 4;

    private const int MaxEmailLength = 254;

    // One address: no whitespace, exactly one '@', a dot in the domain, and no wildcard or list characters.
    [GeneratedRegex(@"^[^\s@*%?,;<>()\[\]\\""]+@[^\s@*%?,;<>()\[\]\\""]+\.[^\s@*%?,;<>()\[\]\\""]+$")]
    private static partial Regex EmailPattern();

    // Shoptet order codes are digits (e.g. 2026001234), occasionally with a letter prefix or dash.
    [GeneratedRegex(@"^[A-Za-z0-9\-]{1,32}$")]
    private static partial Regex OrderCodePattern();

    /// <summary>Trimmed, lower-cased e-mail, or null when blank.</summary>
    public static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    /// <summary>Trimmed order number, or null when blank. A leading '#' (as customers write it) is dropped.</summary>
    public static string? NormalizeOrderCode(string? orderCode)
    {
        if (string.IsNullOrWhiteSpace(orderCode))
            return null;
        var trimmed = orderCode.Trim();
        return trimmed.StartsWith('#') ? trimmed[1..].Trim() : trimmed;
    }

    public static bool IsValidEmail(string normalizedEmail) =>
        normalizedEmail.Length <= MaxEmailLength && EmailPattern().IsMatch(normalizedEmail);

    public static bool IsValidOrderCode(string normalizedCode) => OrderCodePattern().IsMatch(normalizedCode);

    /// <summary>Exact, case-insensitive comparison of the order's e-mail with the e-mail being looked up.</summary>
    public static bool EmailMatches(string? orderEmail, string normalizedEmail) =>
        !string.IsNullOrWhiteSpace(orderEmail)
        && string.Equals(orderEmail.Trim(), normalizedEmail, StringComparison.OrdinalIgnoreCase);

    public static int ClampLimit(int? limit) => Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
}
