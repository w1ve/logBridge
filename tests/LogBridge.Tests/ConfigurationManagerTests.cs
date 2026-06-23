using System.Text.Json;
using System.Text.Json.Serialization;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

public class ConfigurationManagerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _configPath;

    public ConfigurationManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"LogBridge_Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _configPath = Path.Combine(_tempDir, "bridge-config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_CreatesFileWithDefaults()
    {
        var manager = new ConfigurationManager(_configPath);

        var config = manager.Load();

        Assert.True(File.Exists(_configPath));
        Assert.Equal("localhost", config.N3FjpHost);
        Assert.Equal(1100, config.N3FjpPort);
        Assert.Equal(12060, config.N1MmBroadcastPort);
        Assert.Equal(7300, config.ChatServerPort);
        Assert.Equal(8080, config.WebServerPort);
        Assert.Equal(LogLevel.Informational, config.DisplayLogLevel);
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_LogsWarning()
    {
        var warnings = new List<string>();
        var manager = new ConfigurationManager(_configPath);
        manager.SetWarningLogger(w => warnings.Add(w));

        manager.Load();

        Assert.Single(warnings);
        Assert.Contains("not found", warnings[0]);
    }

    [Fact]
    public void Load_WhenFileContainsInvalidJson_RecreatesWithDefaultsAndLogsWarning()
    {
        File.WriteAllText(_configPath, "{ invalid json content !@#$ }");
        var warnings = new List<string>();
        var manager = new ConfigurationManager(_configPath);
        manager.SetWarningLogger(w => warnings.Add(w));

        var config = manager.Load();

        Assert.Equal("localhost", config.N3FjpHost);
        Assert.Equal(1100, config.N3FjpPort);
        Assert.Single(warnings);
        Assert.Contains("invalid JSON", warnings[0]);
    }

    [Fact]
    public void Load_WhenFileContainsValidConfig_ReturnsConfig()
    {
        var original = new BridgeConfiguration
        {
            N3FjpHost = "192.168.1.50",
            N3FjpPort = 2200,
            N1MmBroadcastPort = 13000,
            ChatServerPort = 7400,
            WebServerPort = 9090,
            DisplayLogLevel = LogLevel.Debug
        };
        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };
        File.WriteAllText(_configPath, JsonSerializer.Serialize(original, jsonOptions));

        var manager = new ConfigurationManager(_configPath);
        var config = manager.Load();

        Assert.Equal("192.168.1.50", config.N3FjpHost);
        Assert.Equal(2200, config.N3FjpPort);
        Assert.Equal(13000, config.N1MmBroadcastPort);
        Assert.Equal(7400, config.ChatServerPort);
        Assert.Equal(9090, config.WebServerPort);
        Assert.Equal(LogLevel.Debug, config.DisplayLogLevel);
    }

    [Fact]
    public void Save_WithValidPorts_WritesFileAndReturnsNoErrors()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            N3FjpHost = "10.0.0.1",
            N3FjpPort = 1100,
            N1MmBroadcastPort = 12060,
            ChatServerPort = 7300,
            WebServerPort = 8080,
            DisplayLogLevel = LogLevel.Debug
        };

        var errors = manager.Save(config);

        Assert.Empty(errors);
        Assert.True(File.Exists(_configPath));

        // Verify the saved content can be loaded back
        var loaded = manager.Load();
        Assert.Equal("10.0.0.1", loaded.N3FjpHost);
        Assert.Equal(LogLevel.Debug, loaded.DisplayLogLevel);
    }

    [Fact]
    public void Save_WithPortBelowRange_ReturnsValidationError()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            N3FjpPort = 80 // Below 1024
        };

        var errors = manager.Save(config);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.Contains("N3FjpPort") && e.Contains("1024–65535"));
        Assert.False(File.Exists(_configPath)); // Should not save when validation fails
    }

    [Fact]
    public void Save_WithPortAboveRange_ReturnsValidationError()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            N3FjpPort = 1100,
            N1MmBroadcastPort = 70000 // Above 65535
        };

        var errors = manager.Save(config);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.Contains("N1MmBroadcastPort") && e.Contains("1024–65535"));
    }

    [Fact]
    public void Save_WithMultipleInvalidPorts_ReturnsMultipleErrors()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            N3FjpPort = 0,
            N1MmBroadcastPort = -1,
            ChatServerPort = 100,
            WebServerPort = 99999
        };

        var errors = manager.Save(config);

        Assert.Equal(4, errors.Count);
    }

    [Fact]
    public void Save_PersistsDisplayLogLevel()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            DisplayLogLevel = LogLevel.Debug
        };

        manager.Save(config);
        var loaded = manager.Load();

        Assert.Equal(LogLevel.Debug, loaded.DisplayLogLevel);
    }

    [Fact]
    public void Save_SerializesLogLevelAsString()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            DisplayLogLevel = LogLevel.Debug
        };

        manager.Save(config);
        var json = File.ReadAllText(_configPath);

        Assert.Contains("\"Debug\"", json);
        Assert.DoesNotContain("\"1\"", json); // Should not be numeric
    }

    [Theory]
    [InlineData(1024, true)]
    [InlineData(65535, true)]
    [InlineData(8080, true)]
    [InlineData(1023, false)]
    [InlineData(65536, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(int.MaxValue, false)]
    [InlineData(int.MinValue, false)]
    public void IsValidPort_ReturnsExpectedResult(int port, bool expected)
    {
        Assert.Equal(expected, ConfigurationManager.IsValidPort(port));
    }

    [Fact]
    public void Load_WhenFileIsEmptyString_RecreatesWithDefaults()
    {
        File.WriteAllText(_configPath, "");
        var warnings = new List<string>();
        var manager = new ConfigurationManager(_configPath);
        manager.SetWarningLogger(w => warnings.Add(w));

        var config = manager.Load();

        Assert.Equal("localhost", config.N3FjpHost);
        Assert.Single(warnings);
    }

    [Fact]
    public void Save_WritesIndentedJson()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration();

        manager.Save(config);
        var json = File.ReadAllText(_configPath);

        // Indented JSON has newlines and spaces
        Assert.Contains(Environment.NewLine, json);
        Assert.Contains("  ", json);
    }

    [Fact]
    public void Save_WithBoundaryPort1024_Succeeds()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            N3FjpPort = 1024,
            N1MmBroadcastPort = 1024,
            ChatServerPort = 1024,
            WebServerPort = 1024
        };

        var errors = manager.Save(config);

        Assert.Empty(errors);
    }

    [Fact]
    public void Save_WithBoundaryPort65535_Succeeds()
    {
        var manager = new ConfigurationManager(_configPath);
        var config = new BridgeConfiguration
        {
            N3FjpPort = 65535,
            N1MmBroadcastPort = 65535,
            ChatServerPort = 65535,
            WebServerPort = 65535
        };

        var errors = manager.Save(config);

        Assert.Empty(errors);
    }
}
