using System.Text.Json;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

public class ContestConfigLoaderTests : IDisposable
{
    private readonly string _tempDir;

    public ContestConfigLoaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"LogBridge_ContestTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private string WriteTempConfig(object config)
    {
        var path = Path.Combine(_tempDir, "contest.json");
        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        return path;
    }

    #region Loading a valid configuration file

    [Fact]
    public void Load_ValidConfigFile_ReturnsCorrectContestName()
    {
        var config = new ContestConfiguration
        {
            ContestName = "CQ WW DX",
            ExchangeFields = new List<string> { "zone" },
            DuplicateKeyFields = new List<string> { "callsign", "band", "mode" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["20M"] = new BandDefinition { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new List<string> { "SSB", "CW" }
        };
        var path = WriteTempConfig(config);

        var loader = new ContestConfigLoader(path);

        Assert.Equal("CQ WW DX", loader.ContestName);
    }

    [Fact]
    public void Load_ValidConfigFile_ReturnsCorrectExchangeFields()
    {
        var config = new ContestConfiguration
        {
            ContestName = "ARRL Field Day",
            ExchangeFields = new List<string> { "class", "section" },
            DuplicateKeyFields = new List<string> { "callsign", "band", "mode" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["40M"] = new BandDefinition { Name = "40M", LowerFreqMhz = 7.0, UpperFreqMhz = 7.3 }
            },
            Modes = new List<string> { "SSB" }
        };
        var path = WriteTempConfig(config);

        var loader = new ContestConfigLoader(path);

        Assert.Equal(2, loader.ExchangeFields.Count);
        Assert.Contains("class", loader.ExchangeFields);
        Assert.Contains("section", loader.ExchangeFields);
    }

    [Fact]
    public void Load_ValidConfigFile_ReturnsCorrectBands()
    {
        var config = new ContestConfiguration
        {
            ContestName = "Test Contest",
            ExchangeFields = new List<string> { "exchange" },
            DuplicateKeyFields = new List<string> { "callsign", "band" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["20M"] = new BandDefinition { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 },
                ["40M"] = new BandDefinition { Name = "40M", LowerFreqMhz = 7.0, UpperFreqMhz = 7.3 }
            },
            Modes = new List<string> { "CW", "DIG" }
        };
        var path = WriteTempConfig(config);

        var loader = new ContestConfigLoader(path);

        Assert.Equal(2, loader.Bands.Count);
        Assert.True(loader.Bands.ContainsKey("20M"));
        Assert.Equal(14.0, loader.Bands["20M"].LowerFreqMhz);
        Assert.Equal(14.35, loader.Bands["20M"].UpperFreqMhz);
    }

    [Fact]
    public void Load_ValidConfigFile_PassesValidation()
    {
        var config = new ContestConfiguration
        {
            ContestName = "ARRL Field Day",
            ExchangeFields = new List<string> { "class", "section" },
            DuplicateKeyFields = new List<string> { "callsign", "band", "mode" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["20M"] = new BandDefinition { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new List<string> { "SSB", "CW", "DIG" }
        };
        var path = WriteTempConfig(config);

        var loader = new ContestConfigLoader(path);
        var isValid = loader.Validate(out var errors);

        Assert.True(isValid);
        Assert.Empty(errors);
    }

    #endregion

    #region Configuration with missing required fields returns errors

    [Fact]
    public void Load_ConfigWithMissingContestName_FallsBackToDefaults()
    {
        // A config with empty contest name is invalid and should trigger fallback
        var invalidConfig = new
        {
            ContestName = "",
            ExchangeFields = new[] { "class" },
            DuplicateKeyFields = new[] { "callsign" },
            Bands = new Dictionary<string, object>
            {
                ["20M"] = new { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new[] { "SSB" }
        };
        var path = WriteTempConfig(invalidConfig);

        var loader = new ContestConfigLoader(path);

        // Falls back to defaults because validation fails
        Assert.Equal("ARRL Field Day", loader.ContestName);
    }

    [Fact]
    public void Load_ConfigWithEmptyExchangeFields_FallsBackToDefaults()
    {
        var invalidConfig = new
        {
            ContestName = "Test",
            ExchangeFields = Array.Empty<string>(),
            DuplicateKeyFields = new[] { "callsign" },
            Bands = new Dictionary<string, object>
            {
                ["20M"] = new { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new[] { "SSB" }
        };
        var path = WriteTempConfig(invalidConfig);

        var loader = new ContestConfigLoader(path);

        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.Contains("class", loader.ExchangeFields);
    }

    [Fact]
    public void Load_ConfigWithEmptyDuplicateKeyFields_FallsBackToDefaults()
    {
        var invalidConfig = new
        {
            ContestName = "Test",
            ExchangeFields = new[] { "class" },
            DuplicateKeyFields = Array.Empty<string>(),
            Bands = new Dictionary<string, object>
            {
                ["20M"] = new { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new[] { "SSB" }
        };
        var path = WriteTempConfig(invalidConfig);

        var loader = new ContestConfigLoader(path);

        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.Contains("callsign", loader.DuplicateKeyFields);
    }

    [Fact]
    public void Load_ConfigWithEmptyBands_FallsBackToDefaults()
    {
        var invalidConfig = new
        {
            ContestName = "Test",
            ExchangeFields = new[] { "class" },
            DuplicateKeyFields = new[] { "callsign" },
            Bands = new Dictionary<string, object>(),
            Modes = new[] { "SSB" }
        };
        var path = WriteTempConfig(invalidConfig);

        var loader = new ContestConfigLoader(path);

        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.True(loader.Bands.Count > 0);
    }

    [Fact]
    public void Load_ConfigWithEmptyModes_FallsBackToDefaults()
    {
        var invalidConfig = new
        {
            ContestName = "Test",
            ExchangeFields = new[] { "class" },
            DuplicateKeyFields = new[] { "callsign" },
            Bands = new Dictionary<string, object>
            {
                ["20M"] = new { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = Array.Empty<string>()
        };
        var path = WriteTempConfig(invalidConfig);

        var loader = new ContestConfigLoader(path);

        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.Contains("SSB", loader.Modes);
    }

    [Fact]
    public void Load_ConfigWithInvalidBandRange_FallsBackToDefaults()
    {
        var invalidConfig = new
        {
            ContestName = "Test",
            ExchangeFields = new[] { "class" },
            DuplicateKeyFields = new[] { "callsign" },
            Bands = new Dictionary<string, object>
            {
                ["20M"] = new { Name = "20M", LowerFreqMhz = 14.35, UpperFreqMhz = 14.0 }
            },
            Modes = new[] { "SSB" }
        };
        var path = WriteTempConfig(invalidConfig);

        var loader = new ContestConfigLoader(path);

        // Falls back to defaults because band range is invalid
        Assert.Equal("ARRL Field Day", loader.ContestName);
    }

    [Fact]
    public void Validate_ValidConfig_ReturnsNoErrors()
    {
        var config = new ContestConfiguration
        {
            ContestName = "ARRL Field Day",
            ExchangeFields = new List<string> { "class", "section" },
            DuplicateKeyFields = new List<string> { "callsign", "band", "mode" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["20M"] = new BandDefinition { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new List<string> { "SSB", "CW", "DIG" }
        };
        var path = WriteTempConfig(config);

        var loader = new ContestConfigLoader(path);
        var isValid = loader.Validate(out var errors);

        Assert.True(isValid);
        Assert.Empty(errors);
    }

    #endregion

    #region Fallback to defaults when file is missing or invalid JSON

    [Fact]
    public void Load_WhenFileDoesNotExist_FallsBackToFieldDayDefaults()
    {
        var nonExistentPath = Path.Combine(_tempDir, "does_not_exist.json");

        var loader = new ContestConfigLoader(nonExistentPath);

        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.Contains("class", loader.ExchangeFields);
        Assert.Contains("section", loader.ExchangeFields);
        Assert.Contains("callsign", loader.DuplicateKeyFields);
        Assert.Contains("band", loader.DuplicateKeyFields);
        Assert.Contains("mode", loader.DuplicateKeyFields);
        Assert.Contains("SSB", loader.Modes);
        Assert.Contains("CW", loader.Modes);
        Assert.Contains("DIG", loader.Modes);
        Assert.True(loader.Bands.Count > 0);
    }

    [Fact]
    public void Load_WhenFileContainsInvalidJson_FallsBackToFieldDayDefaults()
    {
        var path = Path.Combine(_tempDir, "contest.json");
        File.WriteAllText(path, "{ this is not valid json !!! }");

        var loader = new ContestConfigLoader(path);

        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.Contains("class", loader.ExchangeFields);
        Assert.Contains("section", loader.ExchangeFields);
    }

    [Fact]
    public void Load_WhenFileIsEmpty_FallsBackToFieldDayDefaults()
    {
        var path = Path.Combine(_tempDir, "contest.json");
        File.WriteAllText(path, "");

        var loader = new ContestConfigLoader(path);

        Assert.Equal("ARRL Field Day", loader.ContestName);
    }

    [Fact]
    public void Load_WhenFileContainsAllInvalidFields_FallsBackToFieldDayDefaults()
    {
        // Valid JSON but invalid contest config (all required fields empty/invalid)
        var invalidConfig = new
        {
            ContestName = "",
            ExchangeFields = Array.Empty<string>(),
            DuplicateKeyFields = Array.Empty<string>(),
            Bands = new Dictionary<string, object>(),
            Modes = Array.Empty<string>()
        };
        var path = Path.Combine(_tempDir, "contest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(invalidConfig));

        var loader = new ContestConfigLoader(path);

        // Should fall back to defaults because config fails validation
        Assert.Equal("ARRL Field Day", loader.ContestName);
        Assert.Contains("class", loader.ExchangeFields);
        Assert.Contains("section", loader.ExchangeFields);
    }

    [Fact]
    public void Load_DefaultConfiguration_PassesValidation()
    {
        var nonExistentPath = Path.Combine(_tempDir, "missing.json");

        var loader = new ContestConfigLoader(nonExistentPath);
        var isValid = loader.Validate(out var errors);

        Assert.True(isValid);
        Assert.Empty(errors);
    }

    #endregion
}
