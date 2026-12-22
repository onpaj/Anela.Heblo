using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Anela.Heblo.Xcc.Telemetry;

/// <summary>A configuration warning raised while services were being registered (before the host exists).</summary>
public sealed record StartupWarning(string Source, string Message);

/// <summary>
/// Collects warnings raised at DI-registration time, when no <see cref="ILogger"/> exists yet, so they can be
/// written to the logging pipeline (and therefore Application Insights) once the host is built.
/// </summary>
public interface IStartupWarnings
{
    /// <summary>Records a warning. The same (source, message) pair is kept only once.</summary>
    void Add(string source, string message);

    /// <summary>Returns the distinct warnings recorded so far, in insertion order.</summary>
    IReadOnlyList<StartupWarning> GetAll();
}

public sealed class StartupWarningCollector : IStartupWarnings
{
    private readonly object _gate = new();
    private readonly List<StartupWarning> _warnings = new();

    public void Add(string source, string message)
    {
        var warning = new StartupWarning(source, message);
        lock (_gate)
        {
            if (!_warnings.Contains(warning))
                _warnings.Add(warning);
        }
    }

    public IReadOnlyList<StartupWarning> GetAll()
    {
        lock (_gate)
            return _warnings.ToArray();
    }
}

public static class StartupWarningsExtensions
{
    public const string LoggerCategory = "Anela.Heblo.Startup";

    /// <summary>
    /// Writes the warning to stderr as <c>[source] message</c> (the container log keeps it) and records it in the
    /// shared <see cref="IStartupWarnings"/> collector so <see cref="LogStartupWarnings"/> can emit it through ILogger.
    /// Messages must name missing settings only, never secret values. When the console line needs detail that may echo
    /// part of a secret (for example a connection-string parser error), pass the full text as <paramref name="consoleMessage"/>
    /// and keep <paramref name="message"/> free of it: only <paramref name="message"/> reaches Application Insights.
    /// </summary>
    public static IServiceCollection AddStartupWarning(
        this IServiceCollection services, string source, string message, string? consoleMessage = null)
    {
        Console.Error.WriteLine($"[{source}] {consoleMessage ?? message}");
        services.GetOrAddStartupWarnings().Add(source, message);
        return services;
    }

    /// <summary>Logs every collected warning once at Warning level with structured <c>Source</c> and <c>Message</c> properties.</summary>
    public static void LogStartupWarnings(this IServiceProvider services)
    {
        var collector = services.GetService<IStartupWarnings>();
        if (collector is null)
            return;

        var warnings = collector.GetAll();
        if (warnings.Count == 0)
            return;

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(LoggerCategory);
        foreach (var warning in warnings)
            logger.LogWarning("Startup configuration warning [{Source}] {Message}", warning.Source, warning.Message);
    }

    private static IStartupWarnings GetOrAddStartupWarnings(this IServiceCollection services)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(IStartupWarnings))?.ImplementationInstance;
        if (existing is IStartupWarnings collector)
            return collector;

        var created = new StartupWarningCollector();
        services.AddSingleton<IStartupWarnings>(created);
        return created;
    }
}
