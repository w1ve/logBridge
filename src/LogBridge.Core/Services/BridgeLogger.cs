using System.Text;
using LogBridge.Core.Enums;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;

namespace LogBridge.Core.Services;

/// <summary>
/// Dual-output logger that writes to a rolling file (always at Debug level)
/// and emits events for UI consumption (filtered by DisplayLogLevel).
/// 
/// Rolling file: 10 MB per file, 10 retained files.
/// File always captures all log levels (Debug and above).
/// UI display is filtered by the configured DisplayLogLevel.
/// 
/// Handles disk/permission errors gracefully: continues operation and raises FileWriteError.
/// </summary>
public class BridgeLogger : IBridgeLogger, IDisposable
{
    private const long MaxFileSizeBytes = 10L * 1024 * 1024; // 10 MB
    private const int MaxRetainedFiles = 10;
    private const string LogFilePrefix = "logbridge";
    private const string LogFileExtension = ".log";

    private readonly string _logDirectory;
    private readonly object _fileLock = new();
    private StreamWriter? _currentWriter;
    private string? _currentFilePath;
    private bool _disposed;
    private bool _fileWriteErrorNotified;

    public LogLevel DisplayLogLevel { get; set; } = LogLevel.Informational;

    public event EventHandler<LogEntry>? LogEmitted;
    public event EventHandler<string>? FileWriteError;

    /// <summary>
    /// Creates a new BridgeLogger.
    /// </summary>
    /// <param name="logDirectory">Directory where rolling log files are stored. Defaults to "logs" under the current directory.</param>
    /// <param name="displayLogLevel">Initial UI display log level.</param>
    public BridgeLogger(string? logDirectory = null, LogLevel displayLogLevel = LogLevel.Informational)
    {
        _logDirectory = logDirectory ?? Path.Combine(Directory.GetCurrentDirectory(), "logs");
        DisplayLogLevel = displayLogLevel;
        InitializeLogFile();
    }

    /// <inheritdoc />
    public void LogDebug(string message, string? context = null, string? entityIds = null)
    {
        WriteEntry(LogLevel.Debug, message, null, context, entityIds);
    }

    /// <inheritdoc />
    public void LogInfo(string message, string? context = null, string? entityIds = null)
    {
        WriteEntry(LogLevel.Informational, message, null, context, entityIds);
    }

    /// <inheritdoc />
    public void LogWarning(string message, string? context = null, string? entityIds = null)
    {
        WriteEntry(LogLevel.Warning, message, null, context, entityIds);
    }

    /// <inheritdoc />
    public void LogError(string message, Exception? exception = null, string? context = null, string? entityIds = null)
    {
        WriteEntry(LogLevel.Error, message, exception, context, entityIds);
    }

    /// <summary>
    /// Logs the loaded configuration values on startup, excluding credentials/passwords.
    /// </summary>
    public void LogConfiguration(BridgeConfiguration config)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Loaded configuration:");
        sb.AppendLine($"  N3FjpHost: {config.N3FjpHost}");
        sb.AppendLine($"  N3FjpPort: {config.N3FjpPort}");
        sb.AppendLine($"  N1MmBroadcastPort: {config.N1MmBroadcastPort}");
        sb.AppendLine($"  ChatServerPort: {config.ChatServerPort}");
        sb.AppendLine($"  WebServerPort: {config.WebServerPort}");
        sb.AppendLine($"  ReconnectIntervalSeconds: {config.ReconnectIntervalSeconds}");
        sb.AppendLine($"  ContestConfigFile: {config.ContestConfigFile}");
        sb.AppendLine($"  N1MmBroadcastDestinations: [{string.Join(", ", config.N1MmBroadcastDestinations)}]");
        sb.AppendLine($"  DisplayLogLevel: {config.DisplayLogLevel}");

        LogInfo(sb.ToString(), context: "Startup");
    }

    /// <summary>
    /// Logs a QSO routing event at Informational level with full routing context.
    /// </summary>
    public void LogQsoRouted(string source, string callsign, string band, string mode, string direction)
    {
        var message = $"QSO routed: {source} → {direction} | {callsign} {band} {mode}";
        LogInfo(message, context: "QsoRouting", entityIds: $"Callsign={callsign}, Band={band}, Mode={mode}");
    }

    /// <summary>
    /// Logs a connection state change at Informational level.
    /// </summary>
    public void LogConnectionStateChange(string previousState, string newState, string remoteEndpoint)
    {
        var message = $"Connection state changed: {previousState} → {newState} (endpoint: {remoteEndpoint})";
        LogInfo(message, context: "ConnectionState", entityIds: $"Endpoint={remoteEndpoint}");
    }

    private void WriteEntry(LogLevel level, string message, Exception? exception, string? context, string? entityIds)
    {
        var entry = new LogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Level = level,
            Message = message,
            Exception = exception,
            Context = context,
            EntityIds = entityIds
        };

        // Always write to rolling file (file captures all levels)
        WriteToFile(entry);

        // Emit event for UI consumption
        LogEmitted?.Invoke(this, entry);
    }

    private void WriteToFile(LogEntry entry)
    {
        lock (_fileLock)
        {
            if (_disposed) return;

            try
            {
                EnsureWriter();

                if (_currentWriter == null) return;

                var line = FormatLogLine(entry);
                _currentWriter.WriteLine(line);
                _currentWriter.Flush();

                // Reset error notification on successful write
                _fileWriteErrorNotified = false;

                // Check actual file size to determine if we need to roll
                if (_currentFilePath != null)
                {
                    var fileInfo = new FileInfo(_currentFilePath);
                    if (fileInfo.Exists && fileInfo.Length >= MaxFileSizeBytes)
                    {
                        RollFile();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                // Handle disk/permission errors gracefully: continue operation, notify UI
                HandleFileWriteError(ex);
            }
        }
    }

    private string FormatLogLine(LogEntry entry)
    {
        var sb = new StringBuilder();
        sb.Append($"[{entry.TimestampUtc:yyyy-MM-dd HH:mm:ss.fff}] ");
        sb.Append($"[{LevelToString(entry.Level)}] ");

        if (!string.IsNullOrEmpty(entry.Context))
        {
            sb.Append($"[{entry.Context}] ");
        }

        sb.Append(entry.Message);

        if (!string.IsNullOrEmpty(entry.EntityIds))
        {
            sb.Append($" | {entry.EntityIds}");
        }

        if (entry.Exception != null)
        {
            sb.AppendLine();
            sb.Append($"  Exception: {entry.Exception.Message}");
            if (entry.Exception.StackTrace != null)
            {
                sb.AppendLine();
                sb.Append($"  StackTrace: {entry.Exception.StackTrace}");
            }
        }

        return sb.ToString();
    }

    private static string LevelToString(LogLevel level) => level switch
    {
        LogLevel.Debug => "DBG",
        LogLevel.Informational => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        _ => "UNK"
    };

    private void InitializeLogFile()
    {
        try
        {
            if (!Directory.Exists(_logDirectory))
            {
                Directory.CreateDirectory(_logDirectory);
            }

            OpenNewLogFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            HandleFileWriteError(ex);
        }
    }

    private void EnsureWriter()
    {
        if (_currentWriter == null)
        {
            try
            {
                OpenNewLogFile();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                HandleFileWriteError(ex);
            }
        }
    }

    private int _fileCounter;

    private void OpenNewLogFile()
    {
        _currentWriter?.Dispose();

        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var counter = Interlocked.Increment(ref _fileCounter);
        _currentFilePath = Path.Combine(_logDirectory, $"{LogFilePrefix}_{timestamp}_{counter:D4}{LogFileExtension}");
        _currentWriter = new StreamWriter(_currentFilePath, append: true, Encoding.UTF8)
        {
            AutoFlush = false
        };
    }

    private void RollFile()
    {
        _currentWriter?.Dispose();
        _currentWriter = null;

        // Remove oldest files if we exceed the retention limit
        PruneOldFiles();

        // Open a fresh file
        OpenNewLogFile();
    }

    private void PruneOldFiles()
    {
        try
        {
            var logFiles = Directory.GetFiles(_logDirectory, $"{LogFilePrefix}_*{LogFileExtension}")
                .OrderBy(f => f)
                .ToList();

            // Keep only MaxRetainedFiles - 1 (we're about to create a new one)
            while (logFiles.Count >= MaxRetainedFiles)
            {
                var oldest = logFiles[0];
                File.Delete(oldest);
                logFiles.RemoveAt(0);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; don't fail on prune errors
            HandleFileWriteError(ex);
        }
    }

    private void HandleFileWriteError(Exception ex)
    {
        // Only notify once per error sequence to avoid spamming the UI
        if (!_fileWriteErrorNotified)
        {
            _fileWriteErrorNotified = true;
            FileWriteError?.Invoke(this, $"Log file write error: {ex.Message}");
        }

        // Close the broken writer so we can retry on next write
        _currentWriter?.Dispose();
        _currentWriter = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        lock (_fileLock)
        {
            _currentWriter?.Flush();
            _currentWriter?.Dispose();
            _currentWriter = null;
        }
    }
}
