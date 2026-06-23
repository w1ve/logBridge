namespace LogBridge.Core.Enums;

/// <summary>
/// Log level for Bridge diagnostics.
/// Informational and Debug are used for UI display filtering (DisplayLogLevel).
/// Warning and Error are always shown in the UI regardless of DisplayLogLevel.
/// The rolling file always captures all levels (Debug and above).
/// </summary>
public enum LogLevel
{
    Debug,
    Informational,
    Warning,
    Error
}
