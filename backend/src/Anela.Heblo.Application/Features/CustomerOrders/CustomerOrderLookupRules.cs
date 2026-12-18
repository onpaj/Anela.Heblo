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

    /// <summary>
    /// Reason returned when an order number comes without an e-mail. The e-mail ties the lookup to the
    /// customer being helped, so a number alone never reveals another customer's order.
    /// </summary>
    public const string EmailRequiredReason =
        "The customer e-mail is required. An order is only returned to the e-mail it was placed with.";

    /// <summary>List pages of 50 scanned per e-mail (at most 200 orders).</summary>
    public const int MaxListPages = 4;

    private const int MaxEmailLength = 254;
    private const int MaxLocalPartLength = 64;

    // One plain ASCII address. Local part: dot-separated atoms of letters, digits and _ + ' -
    // (no leading, trailing or doubled dots). Domain: dot-separated labels of letters, digits and
    // inner hyphens, ending in an alphabetic TLD of 2+ letters or a punycode (xn--) TLD.
    // Everything else is rejected, including wildcards (* % ?), lists (, ;), whitespace and
    // URL/query characters (/ # & =). Unicode (IDN) domains in Unicode form are rejected;
    // the punycode form is accepted.
    [GeneratedRegex(@"^[A-Za-z0-9_+'\-]+(?:\.[A-Za-z0-9_+'\-]+)*@(?:[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?\.)+(?:[A-Za-z]{2,63}|xn--[A-Za-z0-9\-]{1,59})\z")]
    private static partial Regex EmailPattern();

    // Shoptet order codes are digits (e.g. 2026001234), occasionally with a letter prefix or dash.
    [GeneratedRegex(@"^[A-Za-z0-9\-]{1,32}\z")]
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
        normalizedEmail.Length <= MaxEmailLength
        && normalizedEmail.All(char.IsAscii)
        && normalizedEmail.IndexOf('@') is > 0 and <= MaxLocalPartLength
        && EmailPattern().IsMatch(normalizedEmail);

    public static bool IsValidOrderCode(string normalizedCode) => OrderCodePattern().IsMatch(normalizedCode);

    /// <summary>Exact, case-insensitive comparison of the order's e-mail with the e-mail being looked up.</summary>
    public static bool EmailMatches(string? orderEmail, string normalizedEmail) =>
        !string.IsNullOrWhiteSpace(orderEmail)
        && string.Equals(orderEmail.Trim(), normalizedEmail, StringComparison.OrdinalIgnoreCase);

    public static int ClampLimit(int? limit) => Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
}
