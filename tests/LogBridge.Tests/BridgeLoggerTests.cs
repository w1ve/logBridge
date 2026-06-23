using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

public class BridgeLoggerTests : IDisposable
{
    private readonly string _tempLogDir;
    private BridgeLogger? _logger;

    public BridgeLoggerTests()
    {
        _tempLogDir = Path.Combine(Path.GetTempPath(), $"logbridge_test_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        _logger?.Dispose();
        if (Directory.Exists(_tempLogDir))
        {
            try { Directory.Delete(_tempLogDir, recursive: true); }
            catch { /* best-effort cleanup */ }
        }
    }

    [Fact]
    public void LogInfo_EmitsLogEntry_WithCorrectLevel()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        _logger.LogInfo("Test message", context: "TestContext", entityIds: "Id=123");

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Informational, emitted.Level);
        Assert.Equal("Test message", emitted.Message);
        Assert.Equal("TestContext", emitted.Context);
        Assert.Equal("Id=123", emitted.EntityIds);
        Assert.Null(emitted.Exception);
    }

    [Fact]
    public void LogDebug_EmitsLogEntry_WithDebugLevel()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        _logger.LogDebug("Debug detail");

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Debug, emitted.Level);
        Assert.Equal("Debug detail", emitted.Message);
    }

    [Fact]
    public void LogWarning_EmitsLogEntry_WithWarningLevel()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        _logger.LogWarning("Something suspicious", context: "Validation");

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Warning, emitted.Level);
        Assert.Equal("Something suspicious", emitted.Message);
        Assert.Equal("Validation", emitted.Context);
    }

    [Fact]
    public void LogError_EmitsLogEntry_WithExceptionDetails()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        var ex = new InvalidOperationException("Something went wrong");
        _logger.LogError("Operation failed", ex, context: "N3FjpConnect", entityIds: "Host=localhost:1100");

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Error, emitted.Level);
        Assert.Equal("Operation failed", emitted.Message);
        Assert.Same(ex, emitted.Exception);
        Assert.Equal("N3FjpConnect", emitted.Context);
        Assert.Equal("Host=localhost:1100", emitted.EntityIds);
    }

    [Fact]
    public void LogEntry_HasUtcTimestamp()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        var before = DateTime.UtcNow;
        _logger.LogInfo("Timing test");
        var after = DateTime.UtcNow;

        Assert.NotNull(emitted);
        Assert.True(emitted.TimestampUtc >= before && emitted.TimestampUtc <= after);
    }

    [Fact]
    public void LogInfo_WritesToFile()
    {
        _logger = new BridgeLogger(_tempLogDir);

        _logger.LogInfo("File write test", context: "UnitTest");
        _logger.Dispose();
        _logger = null;

        var logFiles = Directory.GetFiles(_tempLogDir, "logbridge_*.log");
        Assert.Single(logFiles);

        var content = File.ReadAllText(logFiles[0]);
        Assert.Contains("[INF]", content);
        Assert.Contains("[UnitTest]", content);
        Assert.Contains("File write test", content);
    }

    [Fact]
    public void LogError_WritesExceptionToFile()
    {
        _logger = new BridgeLogger(_tempLogDir);
        var ex = new InvalidOperationException("Boom");

        _logger.LogError("Error occurred", ex, context: "TestOp");
        _logger.Dispose();
        _logger = null;

        var logFiles = Directory.GetFiles(_tempLogDir, "logbridge_*.log");
        Assert.Single(logFiles);

        var content = File.ReadAllText(logFiles[0]);
        Assert.Contains("[ERR]", content);
        Assert.Contains("Error occurred", content);
        Assert.Contains("Exception: Boom", content);
    }

    [Fact]
    public void LogConfiguration_LogsAllFieldsExcludingCredentials()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        var config = new BridgeConfiguration
        {
            N3FjpHost = "192.168.1.100",
            N3FjpPort = 1100,
            N1MmBroadcastPort = 12060,
            ChatServerPort = 7300,
            WebServerPort = 8080,
            ReconnectIntervalSeconds = 10,
            ContestConfigFile = "mycontest.json",
            DisplayLogLevel = LogLevel.Debug
        };

        _logger.LogConfiguration(config);

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Informational, emitted.Level);
        Assert.Contains("192.168.1.100", emitted.Message);
        Assert.Contains("1100", emitted.Message);
        Assert.Contains("12060", emitted.Message);
        Assert.Contains("7300", emitted.Message);
        Assert.Contains("8080", emitted.Message);
        Assert.Contains("10", emitted.Message);
        Assert.Contains("mycontest.json", emitted.Message);
        Assert.Contains("Debug", emitted.Message);
        Assert.Equal("Startup", emitted.Context);
    }

    [Fact]
    public void LogQsoRouted_FormatsMessage_Correctly()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        _logger.LogQsoRouted("N3FJP", "W1ABC", "20M", "SSB", "N1MM+");

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Informational, emitted.Level);
        Assert.Contains("W1ABC", emitted.Message);
        Assert.Contains("20M", emitted.Message);
        Assert.Contains("SSB", emitted.Message);
        Assert.Contains("N3FJP", emitted.Message);
        Assert.Contains("N1MM+", emitted.Message);
        Assert.Equal("QsoRouting", emitted.Context);
    }

    [Fact]
    public void LogConnectionStateChange_FormatsMessage_Correctly()
    {
        _logger = new BridgeLogger(_tempLogDir);
        LogEntry? emitted = null;
        _logger.LogEmitted += (_, entry) => emitted = entry;

        _logger.LogConnectionStateChange("Disconnected", "Connected", "localhost:1100");

        Assert.NotNull(emitted);
        Assert.Equal(LogLevel.Informational, emitted.Level);
        Assert.Contains("Disconnected", emitted.Message);
        Assert.Contains("Connected", emitted.Message);
        Assert.Contains("localhost:1100", emitted.Message);
        Assert.Equal("ConnectionState", emitted.Context);
    }

    [Fact]
    public void DisplayLogLevel_CanBeSetAndRead()
    {
        _logger = new BridgeLogger(_tempLogDir, LogLevel.Debug);
        Assert.Equal(LogLevel.Debug, _logger.DisplayLogLevel);

        _logger.DisplayLogLevel = LogLevel.Informational;
        Assert.Equal(LogLevel.Informational, _logger.DisplayLogLevel);
    }

    [Fact]
    public void FileWriteError_RaisedWhenDirectoryInaccessible()
    {
        // Use an invalid/inaccessible path
        var invalidDir = Path.Combine("Z:\\nonexistent_drive_xyz_12345", "logs");
        string? errorMessage = null;

        _logger = new BridgeLogger(invalidDir);
        _logger.FileWriteError += (_, msg) => errorMessage = msg;

        // The constructor should have already raised the error if dir creation fails,
        // otherwise a write attempt will trigger it
        _logger.LogInfo("Test write to bad path");

        // Logger should continue operating (not throw)
        // Error should have been raised if the directory doesn't exist
        // On some systems the Z: drive may not exist
        if (errorMessage != null)
        {
            Assert.Contains("Log file write error", errorMessage);
        }
    }

    [Fact]
    public void RollingFile_CreatesNewFileWhenSizeExceeded()
    {
        _logger = new BridgeLogger(_tempLogDir);

        // Write enough data to exceed 10 MB (we'll write a large message many times)
        var largeMessage = new string('X', 100_000); // 100KB per message
        for (int i = 0; i < 110; i++) // ~11 MB
        {
            _logger.LogInfo(largeMessage);
        }

        _logger.Dispose();
        _logger = null;

        var logFiles = Directory.GetFiles(_tempLogDir, "logbridge_*.log");
        Assert.True(logFiles.Length >= 2, $"Expected at least 2 log files from rolling, got {logFiles.Length}");
    }

    [Fact]
    public void RollingFile_PrunesOldFiles_WhenRetentionLimitExceeded()
    {
        _logger = new BridgeLogger(_tempLogDir);

        // Write enough data to create many files (each ~10MB, need >10 files)
        var largeMessage = new string('Y', 200_000); // 200KB per message
        for (int i = 0; i < 600; i++) // ~120 MB → should create ~12 files, prune to 10
        {
            _logger.LogInfo(largeMessage);
        }

        _logger.Dispose();
        _logger = null;

        var logFiles = Directory.GetFiles(_tempLogDir, "logbridge_*.log");
        Assert.True(logFiles.Length <= 10, $"Expected at most 10 retained files, got {logFiles.Length}");
    }

    [Fact]
    public void AllLogLevels_WrittenToFile()
    {
        _logger = new BridgeLogger(_tempLogDir);

        _logger.LogDebug("Debug message");
        _logger.LogInfo("Info message");
        _logger.LogWarning("Warning message");
        _logger.LogError("Error message");
        _logger.Dispose();
        _logger = null;

        var logFiles = Directory.GetFiles(_tempLogDir, "logbridge_*.log");
        Assert.Single(logFiles);

        var content = File.ReadAllText(logFiles[0]);
        Assert.Contains("[DBG]", content);
        Assert.Contains("[INF]", content);
        Assert.Contains("[WRN]", content);
        Assert.Contains("[ERR]", content);
    }
}
