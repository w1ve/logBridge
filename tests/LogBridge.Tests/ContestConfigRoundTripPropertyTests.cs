using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Models;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 13: Contest Configuration Round-Trip
/// Validates: Requirements 11.2
/// 
/// For any valid ContestConfiguration object, serializing to JSON and deserializing
/// produces an identical configuration.
/// </summary>
[Properties(Arbitrary = new[] { typeof(ContestConfigRoundTripArbitraries) })]
public class ContestConfigRoundTripPropertyTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>
    /// Property 13: Contest Configuration Round-Trip
    /// For any valid ContestConfiguration object, serializing to JSON and deserializing
    /// produces an identical configuration.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property ContestConfiguration_RoundTrip_ProducesIdenticalConfiguration(ValidContestConfig wrapper)
    {
        var config = wrapper.Value;

        // Serialize to JSON
        var json = JsonSerializer.Serialize(config, JsonOptions);

        // Deserialize back
        var deserialized = JsonSerializer.Deserialize<ContestConfiguration>(json, JsonOptions);

        if (deserialized == null)
            return false.ToProperty().Label("Deserialized result was null");

        // Verify contest name
        var nameMatch = config.ContestName == deserialized.ContestName;

        // Verify exchange fields
        var exchangeFieldsMatch = config.ExchangeFields.Count == deserialized.ExchangeFields.Count
            && config.ExchangeFields.SequenceEqual(deserialized.ExchangeFields);

        // Verify duplicate key fields
        var duplicateKeyFieldsMatch = config.DuplicateKeyFields.Count == deserialized.DuplicateKeyFields.Count
            && config.DuplicateKeyFields.SequenceEqual(deserialized.DuplicateKeyFields);

        // Verify modes
        var modesMatch = config.Modes.Count == deserialized.Modes.Count
            && config.Modes.SequenceEqual(deserialized.Modes);

        // Verify bands
        var bandsMatch = config.Bands.Count == deserialized.Bands.Count
            && config.Bands.All(kvp =>
                deserialized.Bands.ContainsKey(kvp.Key)
                && kvp.Value.Name == deserialized.Bands[kvp.Key].Name
                && kvp.Value.LowerFreqMhz == deserialized.Bands[kvp.Key].LowerFreqMhz
                && kvp.Value.UpperFreqMhz == deserialized.Bands[kvp.Key].UpperFreqMhz);

        var allMatch = nameMatch && exchangeFieldsMatch && duplicateKeyFieldsMatch && modesMatch && bandsMatch;

        return allMatch.ToProperty()
            .Label($"ContestName match: {nameMatch}")
            .Label($"ExchangeFields match: {exchangeFieldsMatch}")
            .Label($"DuplicateKeyFields match: {duplicateKeyFieldsMatch}")
            .Label($"Modes match: {modesMatch}")
            .Label($"Bands match: {bandsMatch}");
    }
}

/// <summary>
/// Wrapper type for a valid ContestConfiguration object.
/// Used for FsCheck.Xunit test discovery.
/// </summary>
public record ValidContestConfig(ContestConfiguration Value)
{
    public override string ToString() => $"Contest: {Value.ContestName}, Bands: {Value.Bands.Count}, Modes: {Value.Modes.Count}";
}

/// <summary>
/// Custom Arbitrary generators for ContestConfiguration round-trip property testing.
/// </summary>
public static class ContestConfigRoundTripArbitraries
{
    private static readonly string[] BandNames =
        { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M", "70CM", "23CM" };

    /// <summary>
    /// Generates valid ContestConfiguration objects wrapped in ValidContestConfig.
    /// </summary>
    public static Arbitrary<ValidContestConfig> ValidContestConfigArb()
    {
        var gen = from contestName in GenNonEmptyAlphanumericString()
                  from exchangeFields in GenNonEmptyStringList()
                  from duplicateKeyFields in GenNonEmptyStringList()
                  from bands in GenValidBandsDictionary()
                  from modes in GenNonEmptyStringList()
                  select new ValidContestConfig(new ContestConfiguration
                  {
                      ContestName = contestName,
                      ExchangeFields = exchangeFields,
                      DuplicateKeyFields = duplicateKeyFields,
                      Bands = bands,
                      Modes = modes
                  });

        return gen.ToArbitrary();
    }

    /// <summary>
    /// Generates a non-empty alphanumeric string (1-20 chars).
    /// </summary>
    private static Gen<string> GenNonEmptyAlphanumericString()
    {
        return from length in Gen.Choose(1, 20)
               from chars in Gen.ArrayOf(
                   Gen.OneOf(
                       Gen.Choose('A', 'Z').Select(c => (char)c),
                       Gen.Choose('a', 'z').Select(c => (char)c),
                       Gen.Choose('0', '9').Select(c => (char)c)),
                   length)
               select new string(chars);
    }

    /// <summary>
    /// Generates a non-empty list of non-empty strings (1-5 items).
    /// </summary>
    private static Gen<List<string>> GenNonEmptyStringList()
    {
        return from count in Gen.Choose(1, 5)
               from items in Gen.ArrayOf(GenNonEmptyAlphanumericString(), count)
               select items.ToList();
    }

    /// <summary>
    /// Generates a valid bands dictionary with 1-5 entries.
    /// </summary>
    private static Gen<Dictionary<string, BandDefinition>> GenValidBandsDictionary()
    {
        return from count in Gen.Choose(1, 5)
               from shuffled in Gen.Shuffle(BandNames)
               from bands in GenBandDefinitions(shuffled.Take(count).ToArray())
               select bands;
    }

    /// <summary>
    /// Generates band definitions for a set of band names by chaining generators.
    /// </summary>
    private static Gen<Dictionary<string, BandDefinition>> GenBandDefinitions(string[] bandNames)
    {
        Gen<Dictionary<string, BandDefinition>> result = Gen.Constant(new Dictionary<string, BandDefinition>());

        foreach (var name in bandNames)
        {
            var bandName = name;
            result = from dict in result
                     from band in GenValidBandDefinition(bandName)
                     select new Dictionary<string, BandDefinition>(dict)
                     {
                         [bandName] = band
                     };
        }

        return result;
    }

    /// <summary>
    /// Generates a valid BandDefinition with LowerFreqMhz less than UpperFreqMhz.
    /// </summary>
    private static Gen<BandDefinition> GenValidBandDefinition(string name)
    {
        return from lowerInt in Gen.Choose(1, 500)
               from delta in Gen.Choose(1, 100)
               let lower = lowerInt * 0.1
               let upper = lower + (delta * 0.1)
               select new BandDefinition
               {
                   Name = name,
                   LowerFreqMhz = lower,
                   UpperFreqMhz = upper
               };
    }
}
