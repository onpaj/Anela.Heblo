using System.Text.RegularExpressions;

namespace Anela.Heblo.Application.Features.Smartsupp.Infrastructure;

/// <summary>
/// Masks personal data typed into chat messages before a transcript leaves the Smartsupp module:
/// e-mail addresses, Czech/Slovak-style 9-digit phone numbers (digits grouped any way, separated by
/// single spaces, dots or dashes) and postal addresses in their common written forms (street with
/// a "12/3" house number, "ul. Street 8", "Street 15, Town", "602 00 Town" postcode + town).
/// Heuristic, not NER: a street with a plain house number and no town or "ul." prefix, and personal
/// names on their own, pass through.
/// </summary>
internal static class TranscriptPiiMasker
{
    private const string EmailPlaceholder = "[e-mail]";
    private const string PhonePlaceholder = "[telefon]";
    private const string AddressPlaceholder = "[adresa]";

    private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    // One to three words, the first capitalised ("Hlavní", "Na Příkopě", "Námestie SNP").
    private const string StreetWords = @"(?:\p{Lu}[\p{L}.]*\s+)(?:\p{L}[\p{L}.]*\s+){0,2}";
    // Town name with an optional district number ("Brno", "Praha 1"); never the currency "Kč".
    private const string Town = @"(?!K[čc]\b)\p{Lu}\p{Ll}+(?:\s+\d{1,2}(?!\d))?";

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", Options);

    // Optional +/00 and 420/421 prefix, then exactly 9 digits, each pair optionally separated by
    // one space, dot or dash (777 123 456, 777-123-456, 777.12.34.56, 777123456).
    // The lookarounds also look past one separator, so a 9-digit window inside a longer number
    // (order numbers, 1 234 567 890) is left alone, and short ones (prices, dates) never match.
    private static readonly Regex PhonePattern = new(
        @"(?<!\d[ .\-]?)(?:(?:\+|00)?42[01][ .\-]?)?\d(?:[ .\-]?\d){8}(?![ .\-]?\d)", Options);

    // Applied in order; each targets a written address form while leaving product quantities
    // ("Krém 50 ml"), prices ("12990 Kč") and dates alone.
    private static readonly Regex[] AddressPatterns =
    {
        // Street + číslo popisné/orientační: "Hlavní 12/3", "Na Příkopě 1096/17".
        new(StreetWords + @"\d{1,5}/\d{1,4}[a-zA-Z]?(?!\d)", Options),
        // Explicit street prefix: "ul. Masarykova 8", "ulice Krátká 15a".
        new(@"\bul(?:\.|ice)\s+" + StreetWords + @"\d{1,4}[a-zA-Z]?(?!\d)", Options),
        // Street + house number followed by a town: "Krátká 15, Olomouc".
        new(StreetWords + @"\d{1,4}[a-zA-Z]?,\s*" + Town, Options),
        // Postcode + town: "602 00 Brno", "11000 Praha 1".
        new(@"(?<!\d[ .]?)\d{3}\s?\d{2}(?![ .]?\d),?\s+" + Town, Options),
    };

    public static string Mask(string text)
    {
        var masked = PhonePattern.Replace(EmailPattern.Replace(text, EmailPlaceholder), PhonePlaceholder);
        return AddressPatterns.Aggregate(masked, (current, pattern) => pattern.Replace(current, AddressPlaceholder));
    }
}
