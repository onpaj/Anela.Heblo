using System.Text.RegularExpressions;

namespace Anela.Heblo.Application.Features.Smartsupp.Infrastructure;

/// <summary>
/// Masks e-mail addresses and Czech/Slovak-style 9-digit phone numbers typed into chat messages
/// before a transcript leaves the Smartsupp module. Postal addresses are not detected
/// (no reliable pattern without NER).
/// </summary>
internal static class TranscriptPiiMasker
{
    private const string EmailPlaceholder = "[e-mail]";
    private const string PhonePlaceholder = "[telefon]";

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Optional +/00 and 420/421 prefix, then exactly 9 digits in 3-3-3 groups (spaces optional).
    // Digit lookarounds keep longer numbers (order numbers) and short ones (prices) untouched.
    private static readonly Regex PhonePattern = new(
        @"(?<!\d)(?:(?:\+|00)?42[01]\s?)?\d{3}\s?\d{3}\s?\d{3}(?!\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Mask(string text)
    {
        var withoutEmails = EmailPattern.Replace(text, EmailPlaceholder);
        return PhonePattern.Replace(withoutEmails, PhonePlaceholder);
    }
}
