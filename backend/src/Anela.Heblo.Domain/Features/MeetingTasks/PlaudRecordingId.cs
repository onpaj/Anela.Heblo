using System.Text.RegularExpressions;

namespace Anela.Heblo.Domain.Features.MeetingTasks;

/// <summary>
/// Rules for Plaud recording ids. Plaud ids are 32 lowercase hex chars with an optional
/// lowercase-letter prefix ("of_" historically, "f_" since 2026-12-09).
/// Stored form: bare hex for "of_" and legacy bare ids (so existing rows keep matching),
/// the full id for any other prefix (the CLI needs the prefix).
/// </summary>
public static class PlaudRecordingId
{
    private const string LegacyPrefix = "of_";
    private const int HexLength = 32;

    private static readonly Regex ValidId =
        new(@"^([a-z]+_)?[0-9a-f]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValid(string? id) => id is not null && ValidId.IsMatch(id);

    /// <summary>Id as persisted in the database. Input must be valid (see <see cref="IsValid"/>).</summary>
    public static string ToStoredId(string rawId) =>
        rawId.StartsWith(LegacyPrefix, StringComparison.Ordinal) ? rawId[LegacyPrefix.Length..] : rawId;

    /// <summary>Id to pass to the Plaud CLI: prefixed ids as is, legacy bare hex gets "of_".</summary>
    public static string ToCliId(string storedId) =>
        storedId.Length == HexLength ? LegacyPrefix + storedId : storedId;

    /// <summary>The 32-char hex part, used to match the same recording across prefixes.</summary>
    public static string HexPart(string id) =>
        id.Length > HexLength ? id[^HexLength..] : id;
}
