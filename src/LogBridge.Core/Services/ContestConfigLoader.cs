using System.Text.Json;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;

namespace LogBridge.Core.Services;

/// <summary>
/// Loads and validates contest configuration from a JSON file.
/// Implements IContestConfig to provide contest-specific settings to the Bridge.
/// Falls back to ARRL Field Day defaults on load/parse failure.
/// </summary>
public class ContestConfigLoader : IContestConfig
{
    private readonly ContestConfiguration _config;

    public string ContestName => _config.ContestName;
    public IReadOnlyList<string> ExchangeFields => _config.ExchangeFields.AsReadOnly();
    public IReadOnlyList<string> DuplicateKeyFields => _config.DuplicateKeyFields.AsReadOnly();
    public IReadOnlyDictionary<string, BandDefinition> Bands => _config.Bands;
    public IReadOnlyList<string> Modes => _config.Modes.AsReadOnly();

    /// <summary>
    /// Creates a ContestConfigLoader that loads configuration from the specified JSON file.
    /// If the file cannot be read or parsed, falls back to ARRL Field Day defaults.
    /// </summary>
    /// <param name="configFilePath">Path to the contest configuration JSON file.</param>
    public ContestConfigLoader(string configFilePath)
    {
        _config = LoadConfiguration(configFilePath);
    }

    /// <summary>
    /// Creates a ContestConfigLoader with an already-loaded ContestConfiguration object.
    /// Used for testing or when configuration is provided directly.
    /// </summary>
    /// <param name="configuration">The contest configuration to use.</param>
    internal ContestConfigLoader(ContestConfiguration configuration)
    {
        _config = configuration ?? CreateDefaultConfiguration();
    }

    /// <summary>
    /// Validates the current configuration against all required rules.
    /// </summary>
    /// <param name="errors">List of validation error messages, empty if valid.</param>
    /// <returns>True if the configuration is valid, false otherwise.</returns>
    public bool Validate(out IReadOnlyList<string> errors)
    {
        var errorList = new List<string>();

        if (string.IsNullOrWhiteSpace(_config.ContestName))
        {
            errorList.Add("ContestName must be non-empty.");
        }

        if (_config.ExchangeFields == null || _config.ExchangeFields.Count == 0)
        {
            errorList.Add("ExchangeFields must contain at least one entry.");
        }

        if (_config.DuplicateKeyFields == null || _config.DuplicateKeyFields.Count == 0)
        {
            errorList.Add("DuplicateKeyFields must contain at least one entry.");
        }

        if (_config.Bands == null || _config.Bands.Count == 0)
        {
            errorList.Add("Bands must contain at least one entry.");
        }
        else if (_config.Bands != null)
        {
            foreach (var kvp in _config.Bands)
            {
                var band = kvp.Value;
                if (band.LowerFreqMhz <= 0)
                {
                    errorList.Add($"Band '{kvp.Key}': LowerFreqMhz must be greater than 0.");
                }
                if (band.UpperFreqMhz <= 0)
                {
                    errorList.Add($"Band '{kvp.Key}': UpperFreqMhz must be greater than 0.");
                }
                if (band.LowerFreqMhz >= band.UpperFreqMhz)
                {
                    errorList.Add($"Band '{kvp.Key}': LowerFreqMhz ({band.LowerFreqMhz}) must be less than UpperFreqMhz ({band.UpperFreqMhz}).");
                }
            }
        }

        if (_config.Modes == null || _config.Modes.Count == 0)
        {
            errorList.Add("Modes must contain at least one entry.");
        }

        errors = errorList.AsReadOnly();
        return errorList.Count == 0;
    }

    private ContestConfiguration LoadConfiguration(string configFilePath)
    {
        try
        {
            if (!File.Exists(configFilePath))
            {
                Console.WriteLine($"[WARNING] Contest configuration file not found: '{configFilePath}'. Falling back to ARRL Field Day defaults.");
                return CreateDefaultConfiguration();
            }

            var json = File.ReadAllText(configFilePath);
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

            var config = JsonSerializer.Deserialize<ContestConfiguration>(json, options);

            if (config == null)
            {
                Console.WriteLine($"[WARNING] Contest configuration file '{configFilePath}' deserialized to null. Falling back to ARRL Field Day defaults.");
                return CreateDefaultConfiguration();
            }

            // Validate the loaded configuration
            var loader = new ContestConfigLoader(config);
            if (!loader.Validate(out var validationErrors))
            {
                foreach (var error in validationErrors)
                {
                    Console.WriteLine($"[WARNING] Contest config validation error: {error}");
                }
                Console.WriteLine("[WARNING] Falling back to ARRL Field Day defaults due to validation errors.");
                return CreateDefaultConfiguration();
            }

            return config;
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"[WARNING] Failed to parse contest configuration file '{configFilePath}': {ex.Message}. Falling back to ARRL Field Day defaults.");
            return CreateDefaultConfiguration();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WARNING] Error loading contest configuration file '{configFilePath}': {ex.Message}. Falling back to ARRL Field Day defaults.");
            return CreateDefaultConfiguration();
        }
    }

    /// <summary>
    /// Creates the default ARRL Field Day configuration with standard HF bands.
    /// </summary>
    public static ContestConfiguration CreateDefaultConfiguration()
    {
        return new ContestConfiguration
        {
            ContestName = "ARRL Field Day",
            ExchangeFields = new List<string> { "class", "section" },
            DuplicateKeyFields = new List<string> { "callsign", "band", "mode" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["160M"] = new BandDefinition { Name = "160M", LowerFreqMhz = 1.8, UpperFreqMhz = 2.0 },
                ["80M"] = new BandDefinition { Name = "80M", LowerFreqMhz = 3.5, UpperFreqMhz = 4.0 },
                ["40M"] = new BandDefinition { Name = "40M", LowerFreqMhz = 7.0, UpperFreqMhz = 7.3 },
                ["20M"] = new BandDefinition { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 },
                ["15M"] = new BandDefinition { Name = "15M", LowerFreqMhz = 21.0, UpperFreqMhz = 21.45 },
                ["10M"] = new BandDefinition { Name = "10M", LowerFreqMhz = 28.0, UpperFreqMhz = 29.7 },
                ["6M"] = new BandDefinition { Name = "6M", LowerFreqMhz = 50.0, UpperFreqMhz = 54.0 },
                ["2M"] = new BandDefinition { Name = "2M", LowerFreqMhz = 144.0, UpperFreqMhz = 148.0 }
            },
            Modes = new List<string> { "SSB", "CW", "DIG" }
        };
    }
}
