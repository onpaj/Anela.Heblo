using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

/// <summary>Strips secrets from CLI output before it is returned or logged, and masks recording names.</summary>
public static class PlaudOutputRedactor
{
    private const string Placeholder = "[REDACTED]";
    private const RegexOptions Opts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_\-]*(?:\.[A-Za-z0-9_\-]*)*", Opts);

    private static readonly Regex Bearer = new(@"Bearer\s+\S+", Opts | RegexOptions.IgnoreCase);

    private static readonly Regex TokenValue = new(
        "(?<key>[\"']?(?:access|refresh)[_-]?token[\"']?\\s*[:=]\\s*)(?<value>\"[^\"]*\"|'[^']*'|[^\\s,;&}]+)",
        Opts | RegexOptions.IgnoreCase);

    private static readonly Regex LongRun = new(@"[A-Za-z0-9+/_\-]{41,}={0,2}", Opts);

    public static string Redact(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0)
        {
            return string.Empty;
        }

        var result = TokenValue.Replace(text, m => m.Groups["key"].Value + Placeholder);
        result = Bearer.Replace(result, "Bearer " + Placeholder);
        result = Jwt.Replace(result, Placeholder);
        result = LongRun.Replace(result, Placeholder);

        return result.Length > maxLength ? result[..maxLength] : result;
    }

    /// <summary><c>name(len=N)#hex6</c>; lets the same recording be recognised without exposing its name.</summary>
    public static string MaskName(string name)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(name));
        var hex = Convert.ToHexString(hash)[..6].ToLowerInvariant();
        return $"name(len={name.Length})#{hex}";
    }
}
