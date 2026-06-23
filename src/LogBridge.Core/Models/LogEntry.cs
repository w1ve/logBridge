using LogBridge.Core.Enums;

namespace LogBridge.Core.Models;

/// <summary>
/// Represents a single log entry with full diagnostic context.
/// </summary>
public class LogEntry
{
    /// <summary>UTC timestamp when the log entry was created.</summary>
    public DateTime TimestampUtc { get; init; }

    /// <summary>Severity level of the log entry.</summary>
    public LogLevel Level { get; init; }

    /// <summary>Human-readable log message.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Optional exception associated with the log entry.</summary>
    public Exception? Exception { get; init; }

    /// <summary>Optional context describing the operation being performed (e.g., "QsoRouting", "N3FjpConnect").</summary>
    public string? Context { get; init; }

    /// <summary>Optional entity identifiers related to the log entry (e.g., callsign, band).</summary>
    public string? EntityIds { get; init; }
}
