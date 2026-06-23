using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Wrapper types for duplicate detection property tests.
/// </summary>
public record struct SameCasingTestCase(string Callsign, string Band, string Mode, string CasingVariation);
public record struct DifferentCallsignTestCase(string Callsign1, string Callsign2, string Band, string Mode);
public record struct DifferentBandTestCase(string Callsign, string Band1, string Band2, string Mode);
public record struct DifferentModeTestCase(string Callsign, string Band, string Mode1, string Mode2);

/// <summary>
/// Custom Arbitrary generators for duplicate detection tests.
/// </summary>
public class DuplicateDetectionArbitraries
{
    private static readonly string[] Bands = { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };
    private static readonly string[] Modes = { "SSB", "CW", "DIG", "FM", "RTTY" };

    private static Gen<string> CallsignGen()
    {
        var charGen = Gen.Elements('A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X',
            'Y', 'Z', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return Gen.Choose(1, 12).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    private static Gen<string> RandomCasingGen(string input)
    {
        return Gen.ArrayOf(Gen.Elements(true, false), input.Length)
            .Select(upperFlags =>
            {
                var chars = new char[input.Length];
                for (int i = 0; i < input.Length; i++)
                {
                    chars[i] = upperFlags[i]
                        ? char.ToUpperInvariant(input[i])
                        : char.ToLowerInvariant(input[i]);
                }
                return new string(chars);
            });
    }

    public static Arbitrary<SameCasingTestCase> ArbitrarySameCasingTestCase()
    {
        var gen = CallsignGen().SelectMany(callsign =>
            Gen.Elements(Bands).SelectMany(band =>
                Gen.Elements(Modes).SelectMany(mode =>
                    RandomCasingGen(callsign).Select(casingVariation =>
                        new SameCasingTestCase(callsign, band, mode, casingVariation)))));

        return Arb.From(gen);
    }

    public static Arbitrary<DifferentCallsignTestCase> ArbitraryDifferentCallsignTestCase()
    {
        var gen = CallsignGen().SelectMany(callsign1 =>
            CallsignGen()
                .Where(c2 => !c2.Equals(callsign1, StringComparison.OrdinalIgnoreCase))
                .SelectMany(callsign2 =>
                    Gen.Elements(Bands).SelectMany(band =>
                        Gen.Elements(Modes).Select(mode =>
                            new DifferentCallsignTestCase(callsign1, callsign2, band, mode)))));

        return Arb.From(gen);
    }

    public static Arbitrary<DifferentBandTestCase> ArbitraryDifferentBandTestCase()
    {
        var gen = CallsignGen().SelectMany(callsign =>
            Gen.Elements(Bands).SelectMany(band1 =>
                Gen.Elements(Bands)
                    .Where(b2 => b2 != band1)
                    .SelectMany(band2 =>
                        Gen.Elements(Modes).Select(mode =>
                            new DifferentBandTestCase(callsign, band1, band2, mode)))));

        return Arb.From(gen);
    }

    public static Arbitrary<DifferentModeTestCase> ArbitraryDifferentModeTestCase()
    {
        var gen = CallsignGen().SelectMany(callsign =>
            Gen.Elements(Bands).SelectMany(band =>
                Gen.Elements(Modes).SelectMany(mode1 =>
                    Gen.Elements(Modes)
                        .Where(m2 => m2 != mode1)
                        .Select(mode2 =>
                            new DifferentModeTestCase(callsign, band, mode1, mode2)))));

        return Arb.From(gen);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 6: Duplicate Detection (Case-Insensitive)
///
/// For any QsoRecord added to the duplicate index, a subsequent QsoRecord with the same
/// callsign (in any mixture of upper/lower case), same band, and same mode SHALL be
/// detected as a duplicate and discarded without forwarding.
///
/// **Validates: Requirements 5.1, 5.2, 5.3, 5.4**
/// </summary>
[Properties(Arbitrary = new[] { typeof(DuplicateDetectionArbitraries) })]
public class DuplicateDetectionPropertyTests
{
    /// <summary>
    /// Property: After adding a QSO, lookup with the same callsign in any casing
    /// returns duplicate (case-insensitive match on callsign with same band and mode).
    /// </summary>
    [Property(MaxTest = 100)]
    public Property SameCallsignAnyCasing_IsDuplicate(SameCasingTestCase testCase)
    {
        var index = new DuplicateIndex();
        var record = new QsoRecord
        {
            Callsign = testCase.Callsign,
            Band = testCase.Band,
            Mode = testCase.Mode,
            TimestampUtc = DateTime.UtcNow,
            Source = QsoSource.N3Fjp
        };
        var key = new DuplicateKey(testCase.Callsign, testCase.Band, testCase.Mode);
        index.Add(key, record);

        // Lookup with different casing should still detect as duplicate
        return index.IsDuplicate(testCase.CasingVariation, testCase.Band, testCase.Mode)
            .Label($"Expected duplicate for callsign '{testCase.CasingVariation}' " +
                   $"(original '{testCase.Callsign}') on {testCase.Band}/{testCase.Mode}");
    }

    /// <summary>
    /// Property: A different callsign (not just a casing variation) with the same band
    /// and mode does NOT return duplicate.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property DifferentCallsign_IsNotDuplicate(DifferentCallsignTestCase testCase)
    {
        var index = new DuplicateIndex();
        var record = new QsoRecord
        {
            Callsign = testCase.Callsign1,
            Band = testCase.Band,
            Mode = testCase.Mode,
            TimestampUtc = DateTime.UtcNow,
            Source = QsoSource.N1Mm
        };
        var key = new DuplicateKey(testCase.Callsign1, testCase.Band, testCase.Mode);
        index.Add(key, record);

        // Different callsign should not be detected as duplicate
        return (!index.IsDuplicate(testCase.Callsign2, testCase.Band, testCase.Mode))
            .Label($"'{testCase.Callsign2}' should not be duplicate of '{testCase.Callsign1}' " +
                   $"on {testCase.Band}/{testCase.Mode}");
    }

    /// <summary>
    /// Property: Same callsign and mode but different band does NOT return duplicate.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property SameCallsignDifferentBand_IsNotDuplicate(DifferentBandTestCase testCase)
    {
        var index = new DuplicateIndex();
        var record = new QsoRecord
        {
            Callsign = testCase.Callsign,
            Band = testCase.Band1,
            Mode = testCase.Mode,
            TimestampUtc = DateTime.UtcNow,
            Source = QsoSource.N3Fjp
        };
        var key = new DuplicateKey(testCase.Callsign, testCase.Band1, testCase.Mode);
        index.Add(key, record);

        // Same callsign on different band should not be duplicate
        return (!index.IsDuplicate(testCase.Callsign, testCase.Band2, testCase.Mode))
            .Label($"'{testCase.Callsign}' on {testCase.Band2}/{testCase.Mode} should not be " +
                   $"duplicate of {testCase.Band1}/{testCase.Mode}");
    }

    /// <summary>
    /// Property: Same callsign and band but different mode does NOT return duplicate.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property SameCallsignDifferentMode_IsNotDuplicate(DifferentModeTestCase testCase)
    {
        var index = new DuplicateIndex();
        var record = new QsoRecord
        {
            Callsign = testCase.Callsign,
            Band = testCase.Band,
            Mode = testCase.Mode1,
            TimestampUtc = DateTime.UtcNow,
            Source = QsoSource.N1Mm
        };
        var key = new DuplicateKey(testCase.Callsign, testCase.Band, testCase.Mode1);
        index.Add(key, record);

        // Same callsign on different mode should not be duplicate
        return (!index.IsDuplicate(testCase.Callsign, testCase.Band, testCase.Mode2))
            .Label($"'{testCase.Callsign}' on {testCase.Band}/{testCase.Mode2} should not be " +
                   $"duplicate of {testCase.Band}/{testCase.Mode1}");
    }
}
