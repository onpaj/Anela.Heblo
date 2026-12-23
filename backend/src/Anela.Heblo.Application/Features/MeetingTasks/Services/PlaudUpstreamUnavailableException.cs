namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

/// <summary>
/// Thrown when Plaud's upstream is unavailable: either its API answered with a 5xx status, or the CLI
/// could not reach Plaud at all (<c>[UNREACHABLE]</c>, e.g. a connect timeout), in which case there is no status code.
/// Distinct from an auth failure: the CLI ran and authenticated (or never got far enough to need to).
/// </summary>
public sealed class PlaudUpstreamUnavailableException : InvalidOperationException
{
    /// <summary>HTTP status returned by Plaud, or null when Plaud could not be reached at all.</summary>
    public int? StatusCode { get; }

    public PlaudUpstreamUnavailableException(int statusCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>Plaud could not be reached (no HTTP response): connect timeout, DNS or network failure.</summary>
    public PlaudUpstreamUnavailableException(string message)
        : base(message)
    {
    }
}
