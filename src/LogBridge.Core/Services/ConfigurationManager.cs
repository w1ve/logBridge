using System.Text.Json;
using System.Text.Json.Serialization;
using LogBridge.Core.Models;

namespace LogBridge.Core.Services;

/// <summary>
/// Manages loading and saving of BridgeConfiguration to/from a local JSON file.
/// Creates a file with default values if not present, and validates port ranges on save.
/// </summary>
public class ConfigurationManager
{
    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions;

    private Action<string>? _warningLogger;

    public ConfigurationManager(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(Directory.GetCurrentDirectory(), "bridge-config.json");
        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };
    }

    /// <summary>
    /// Sets a callback for logging warnings (e.g., when config file is missing or invalid).
    /// </summary>
    public void SetWarningLogger(Action<string> logger)
    {
        _warningLogger = logger;
    }

    /// <summary>
    /// Validates whether a port number is within the acceptable range (1024–65535).
    /// </summary>
    public static bool IsValidPort(int port)
    {
        return port >= 1024 && port <= 65535;
    }

    /// <summary>
    /// Loads the BridgeConfiguration from the JSON file.
    /// If the file is missing or contains invalid JSON, creates a new file with defaults and logs a warning.
    /// </summary>
    public BridgeConfiguration Load()
    {
        if (!File.Exists(_filePath))
        {
            LogWarning($"Configuration file not found at '{_filePath}'. Creating with default values.");
            var defaults = new BridgeConfiguration();
            SaveToFile(defaults);
            return defaults;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var config = JsonSerializer.Deserialize<BridgeConfiguration>(json, _jsonOptions);

            if (config == null)
            {
                LogWarning($"Configuration file at '{_filePath}' deserialized to null. Recreating with default values.");
                var defaults = new BridgeConfiguration();
                SaveToFile(defaults);
                return defaults;
            }

            return config;
        }
        catch (JsonException ex)
        {
            LogWarning($"Configuration file at '{_filePath}' contains invalid JSON: {ex.Message}. Recreating with default values.");
            var defaults = new BridgeConfiguration();
            SaveToFile(defaults);
            return defaults;
        }
    }

    /// <summary>
    /// Validates and saves the BridgeConfiguration to the JSON file.
    /// Returns a list of validation errors if any port values are out of range.
    /// An empty list indicates successful save.
    /// </summary>
    public List<string> Save(BridgeConfiguration config)
    {
        var errors = ValidatePorts(config);

        if (errors.Count > 0)
        {
            return errors;
        }

        SaveToFile(config);
        return errors;
    }

    private List<string> ValidatePorts(BridgeConfiguration config)
    {
        var errors = new List<string>();

        if (!IsValidPort(config.N3FjpPort))
        {
            errors.Add($"N3FjpPort value {config.N3FjpPort} is outside the valid range (1024–65535).");
        }

        if (!IsValidPort(config.N1MmBroadcastPort))
        {
            errors.Add($"N1MmBroadcastPort value {config.N1MmBroadcastPort} is outside the valid range (1024–65535).");
        }

        if (!IsValidPort(config.ChatServerPort))
        {
            errors.Add($"ChatServerPort value {config.ChatServerPort} is outside the valid range (1024–65535).");
        }

        if (!IsValidPort(config.WebServerPort))
        {
            errors.Add($"WebServerPort value {config.WebServerPort} is outside the valid range (1024–65535).");
        }

        if (!IsValidPort(config.WebChatDiscoveryPort))
        {
            errors.Add($"WebChatDiscoveryPort value {config.WebChatDiscoveryPort} is outside the valid range (1024–65535).");
        }

        return errors;
    }

    private void SaveToFile(BridgeConfiguration config)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(config, _jsonOptions);
        File.WriteAllText(_filePath, json);
    }

    private void LogWarning(string message)
    {
        _warningLogger?.Invoke(message);
    }
}
