namespace Anela.Heblo.Application.Features.MeetingTasks.Services;

/// <summary>Thrown when the Plaud CLI lock could not be obtained within the allowed time.</summary>
public sealed class PlaudBusyException : Exception
{
    public PlaudBusyException()
        : base("Plaud CLI is busy (another call holds the lock).")
    {
    }
}
