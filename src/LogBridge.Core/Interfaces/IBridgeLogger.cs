using LogBridge.Core.Enums;
using LogBridge.Core.Models;

namespace LogBridge.Core.Interfaces;

/// <summary>
/// Bridge-specific logger that writes to a rolling file (always at Debug level)
/// and emits events for UI consumption (filtered by DisplayLogLevel).
/// </summary>
public interface IBridgeLogger
{
    /// <summary>Logs a debug-level message (raw datagrams, duplicate hits, heartbeats, parser details).</summary>
    void LogDebug(string message, string? context = null, string? entityIds = null);

    /// <summary>Logs an informational message (QSO routing events, connection state changes, startup config).</summary>
    void LogInfo(string message, string? context = null, string? entityIds = null);

    /// <summary>Logs a warning message (missing fields, unmatched corrections, queue overflow).</summary>
    void LogWarning(string message, string? context = null, string? entityIds = null);

    /// <summary>Logs an error with optional exception (UTC timestamp, operation, entity IDs, exception message, stack trace).</summary>
    void LogError(string message, Exception? exception = null, string? context = null, string? entityIds = null);

    /// <summary>
    /// Raised for every log entry. UI consumers subscribe to display entries
    /// filtered by DisplayLogLevel.
    /// </summary>
    event EventHandler<LogEntry> LogEmitted;

    /// <summary>
    /// The minimum log level to display in the UI panel.
    /// The rolling file always writes at Debug level regardless of this setting.
    /// </summary>
    LogLevel DisplayLogLevel { get; set; }

    /// <summary>
    /// Raised when the rolling file encounters a disk/permission error.
    /// The logger continues operation; the UI should display a warning.
    /// </summary>
    event EventHandler<string> FileWriteError;
}
