using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 14: Contest Configuration Validation
/// Validates: Requirements 11.4
///
/// For any contest configuration that is missing one or more required fields
/// (contest name, exchange fields, duplicate key fields) or contains invalid values
/// (empty arrays, invalid band ranges), the validator SHALL reject the configuration
/// and return error messages identifying the specific validation failures.
/// </summary>
[Properties(Arbitrary = new[] { typeof(InvalidContestConfigArbitraries) })]
public class ContestConfigValidationPropertyTests
{
    /// <summary>
    /// Property 14: Contest Configuration Validation
    /// Generate invalid configurations (missing fields, empty arrays, invalid ranges).
    /// Test: validator rejects and returns specific error messages.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property InvalidConfigurations_AreRejectedWithSpecificErrors(InvalidContestConfig input)
    {
        var loader = new ContestConfigLoader(input.Config);
        var isValid = loader.Validate(out var errors);

        // Must be rejected
        var rejected = !isValid;
        // Must have at least one error message
        var hasErrors = errors.Count > 0;
        // Error messages should reference the specific invalid aspect
        var hasRelevantError = errors.Any(e =>
            ContainsRelevantErrorMessage(e, input.InvalidityType));

        return rejected
            .Label($"Expected validation to reject config with invalidity '{input.InvalidityType}'")
            .And(hasErrors
                .Label($"Expected at least one error message for invalidity '{input.InvalidityType}'"))
            .And(hasRelevantError
                .Label($"Expected error mentioning '{input.InvalidityType}' in: [{string.Join("; ", errors)}]"));
    }

    /// <summary>
    /// Checks whether the error message is relevant to the invalidity type.
    /// </summary>
    private static bool ContainsRelevantErrorMessage(string error, string invalidityType)
    {
        return invalidityType switch
        {
            "ContestName" => error.Contains("ContestName", StringComparison.OrdinalIgnoreCase),
            "ExchangeFields" => error.Contains("ExchangeFields", StringComparison.OrdinalIgnoreCase),
            "DuplicateKeyFields" => error.Contains("DuplicateKeyFields", StringComparison.OrdinalIgnoreCase),
            "Bands" => error.Contains("Band", StringComparison.OrdinalIgnoreCase),
            "Modes" => error.Contains("Modes", StringComparison.OrdinalIgnoreCase),
            "LowerFreqMhz" => error.Contains("LowerFreqMhz", StringComparison.OrdinalIgnoreCase),
            "UpperFreqMhz" => error.Contains("UpperFreqMhz", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
}

/// <summary>
/// Wrapper type for an invalid contest configuration with its invalidity description.
/// </summary>
public record InvalidContestConfig(ContestConfiguration Config, string InvalidityType)
{
    public override string ToString() =>
        $"InvalidContestConfig(Type={InvalidityType}, ContestName='{Config.ContestName}', " +
        $"ExchangeFields=[{Config.ExchangeFields?.Count ?? 0}], " +
        $"DuplicateKeyFields=[{Config.DuplicateKeyFields?.Count ?? 0}], " +
        $"Bands=[{Config.Bands?.Count ?? 0}], " +
        $"Modes=[{Config.Modes?.Count ?? 0}])";
}

/// <summary>
/// Custom FsCheck Arbitraries for generating invalid ContestConfiguration objects.
/// Each generated config has exactly one type of invalidity so we can verify
/// the validator produces the correct specific error message.
/// </summary>
public static class InvalidContestConfigArbitraries
{
    /// <summary>
    /// Generates invalid ContestConfiguration objects with various types of invalidity:
    /// - Missing/empty ContestName
    /// - Empty ExchangeFields
    /// - Empty DuplicateKeyFields
    /// - Empty Bands
    /// - Empty Modes
    /// - Invalid band ranges (LowerFreqMhz <= 0, UpperFreqMhz <= 0, Lower >= Upper)
    /// </summary>
    public static Arbitrary<InvalidContestConfig> InvalidContestConfigArb()
    {
        var gen = Gen.OneOf(
            GenMissingContestName(),
            GenEmptyExchangeFields(),
            GenEmptyDuplicateKeyFields(),
            GenEmptyBands(),
            GenEmptyModes(),
            GenInvalidBandRange_LowerZeroOrNegative(),
            GenInvalidBandRange_UpperZeroOrNegative(),
            GenInvalidBandRange_LowerGreaterThanOrEqualUpper()
        );

        return gen.ToArbitrary();
    }

    /// <summary>
    /// Generates a config with empty/whitespace ContestName.
    /// </summary>
    private static Gen<InvalidContestConfig> GenMissingContestName()
    {
        return Gen.Elements("", " ", "  ", "\t")
            .Select(name =>
            {
                var config = CreateValidBaseConfig();
                config.ContestName = name;
                return new InvalidContestConfig(config, "ContestName");
            });
    }

    /// <summary>
    /// Generates a config with empty ExchangeFields list or null.
    /// </summary>
    private static Gen<InvalidContestConfig> GenEmptyExchangeFields()
    {
        return Gen.Elements(0, 1).Select(variant =>
        {
            var config = CreateValidBaseConfig();
            config.ExchangeFields = variant == 0
                ? new List<string>()
                : null!;
            return new InvalidContestConfig(config, "ExchangeFields");
        });
    }

    /// <summary>
    /// Generates a config with empty DuplicateKeyFields list or null.
    /// </summary>
    private static Gen<InvalidContestConfig> GenEmptyDuplicateKeyFields()
    {
        return Gen.Elements(0, 1).Select(variant =>
        {
            var config = CreateValidBaseConfig();
            config.DuplicateKeyFields = variant == 0
                ? new List<string>()
                : null!;
            return new InvalidContestConfig(config, "DuplicateKeyFields");
        });
    }

    /// <summary>
    /// Generates a config with empty Bands dictionary or null.
    /// </summary>
    private static Gen<InvalidContestConfig> GenEmptyBands()
    {
        return Gen.Elements(0, 1).Select(variant =>
        {
            var config = CreateValidBaseConfig();
            config.Bands = variant == 0
                ? new Dictionary<string, BandDefinition>()
                : null!;
            return new InvalidContestConfig(config, "Bands");
        });
    }

    /// <summary>
    /// Generates a config with empty Modes list or null.
    /// </summary>
    private static Gen<InvalidContestConfig> GenEmptyModes()
    {
        return Gen.Elements(0, 1).Select(variant =>
        {
            var config = CreateValidBaseConfig();
            config.Modes = variant == 0
                ? new List<string>()
                : null!;
            return new InvalidContestConfig(config, "Modes");
        });
    }

    /// <summary>
    /// Generates a config with a band whose LowerFreqMhz is zero or negative.
    /// </summary>
    private static Gen<InvalidContestConfig> GenInvalidBandRange_LowerZeroOrNegative()
    {
        return Gen.Choose(-100, 0).Select(lowerInt =>
        {
            var config = CreateValidBaseConfig();
            config.Bands = new Dictionary<string, BandDefinition>
            {
                ["TestBand"] = new BandDefinition
                {
                    Name = "TestBand",
                    LowerFreqMhz = lowerInt * 0.1,
                    UpperFreqMhz = 14.35
                }
            };
            return new InvalidContestConfig(config, "LowerFreqMhz");
        });
    }

    /// <summary>
    /// Generates a config with a band whose UpperFreqMhz is zero or negative.
    /// </summary>
    private static Gen<InvalidContestConfig> GenInvalidBandRange_UpperZeroOrNegative()
    {
        return Gen.Choose(-100, 0).Select(upperInt =>
        {
            var config = CreateValidBaseConfig();
            config.Bands = new Dictionary<string, BandDefinition>
            {
                ["TestBand"] = new BandDefinition
                {
                    Name = "TestBand",
                    LowerFreqMhz = 14.0,
                    UpperFreqMhz = upperInt * 0.1
                }
            };
            return new InvalidContestConfig(config, "UpperFreqMhz");
        });
    }

    /// <summary>
    /// Generates a config with a band whose LowerFreqMhz >= UpperFreqMhz.
    /// </summary>
    private static Gen<InvalidContestConfig> GenInvalidBandRange_LowerGreaterThanOrEqualUpper()
    {
        return Gen.Choose(1, 500).SelectMany(baseInt =>
            Gen.Choose(0, 100).Select(delta =>
            {
                double upper = baseInt * 0.1;
                double lower = upper + (delta * 0.1); // lower >= upper
                var config = CreateValidBaseConfig();
                config.Bands = new Dictionary<string, BandDefinition>
                {
                    ["TestBand"] = new BandDefinition
                    {
                        Name = "TestBand",
                        LowerFreqMhz = lower,
                        UpperFreqMhz = upper
                    }
                };
                return new InvalidContestConfig(config, "LowerFreqMhz");
            }));
    }

    /// <summary>
    /// Creates a valid base configuration that passes validation.
    /// Individual generators then mutate one aspect to make it invalid.
    /// </summary>
    private static ContestConfiguration CreateValidBaseConfig()
    {
        return new ContestConfiguration
        {
            ContestName = "Test Contest",
            ExchangeFields = new List<string> { "exchange1" },
            DuplicateKeyFields = new List<string> { "callsign", "band", "mode" },
            Bands = new Dictionary<string, BandDefinition>
            {
                ["20M"] = new BandDefinition { Name = "20M", LowerFreqMhz = 14.0, UpperFreqMhz = 14.35 }
            },
            Modes = new List<string> { "SSB", "CW" }
        };
    }
}
