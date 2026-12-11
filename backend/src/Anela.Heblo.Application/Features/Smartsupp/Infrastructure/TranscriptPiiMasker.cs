using System.Text.RegularExpressions;

namespace Anela.Heblo.Application.Features.Smartsupp.Infrastructure;

/// <summary>
/// Masks e-mail addresses and Czech/Slovak-style 9-digit phone numbers typed into chat messages
/// before a transcript leaves the Smartsupp module. Phone digits may be grouped any way and
/// separated by single spaces, dots or dashes. Postal addresses are not detected
/// (no reliable pattern without NER).
/// </summary>
internal static class TranscriptPiiMasker
{
    private const string EmailPlaceholder = "[e-mail]";
    private const string PhonePlaceholder = "[telefon]";

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Optional +/00 and 420/421 prefix, then exactly 9 digits, each pair optionally separated by
    // one space, dot or dash (777 123 456, 777-123-456, 777.12.34.56, 777123456).
    // The lookarounds also look past one separator, so a 9-digit window inside a longer number
    // (order numbers, 1 234 567 890) is left alone, and short ones (prices, dates) never match.
    private static readonly Regex PhonePattern = new(
        @"(?<!\d[ .\-]?)(?:(?:\+|00)?42[01][ .\-]?)?\d(?:[ .\-]?\d){8}(?![ .\-]?\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Mask(string text)
    {
        var withoutEmails = EmailPattern.Replace(text, EmailPlaceholder);
        return PhonePattern.Replace(withoutEmails, PhonePlaceholder);
    }
}
