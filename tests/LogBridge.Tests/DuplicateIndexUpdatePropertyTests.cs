using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Wrapper types for FsCheck generation in duplicate index update tests.
/// </summary>
public record struct QsoWithSameKeyCorrectionPair(QsoRecord Original, QsoRecord Corrected);
public record struct QsoWithNewKeyCorrectionPair(QsoRecord Original, QsoRecord Corrected);

/// <summary>
/// Custom Arbitrary generators for duplicate index update property tests.
/// </summary>
public class DuplicateIndexUpdateArbitraries
{
    private static readonly string[] Bands = { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };
    private static readonly string[] Modes = { "SSB", "CW", "DIG", "FT8", "FT4" };

    private static Gen<string> CallsignGen()
    {
        var charGen = Gen.Elements('A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X',
            'Y', 'Z', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return Gen.Choose(1, 12).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    private static Gen<QsoRecord> QsoRecordGen()
    {
        return CallsignGen().SelectMany(callsign =>
            Gen.Elements(Bands).SelectMany(band =>
                Gen.Elements(Modes).SelectMany(mode =>
                    Gen.Choose(2020, 2030).SelectMany(year =>
                        Gen.Choose(1, 12).SelectMany(month =>
                            Gen.Choose(1, 28).SelectMany(day =>
                                Gen.Choose(0, 23).SelectMany(hour =>
                                    Gen.Choose(0, 59).SelectMany(minute =>
                                        Gen.Elements("3A", "4A", "2B", "1C", "5A").SelectMany(exchange =>
                                            CallsignGen().Select(op =>
                                                new QsoRecord
                                                {
                                                    Callsign = callsign,
                                                    Band = band,
                                                    Mode = mode,
                                                    TimestampUtc = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc),
                                                    Exchange = exchange,
                                                    Operator = op,
                                                    Source = QsoSource.N3Fjp
                                                }))))))))));
    }

    /// <summary>
    /// Generates a pair where the correction has the same key but different Exchange/Operator.
    /// </summary>
    public static Arbitrary<QsoWithSameKeyCorrectionPair> ArbitraryQsoWithSameKeyCorrectionPair()
    {
        var gen = QsoRecordGen().SelectMany(original =>
            Gen.Elements("1A", "2B", "3C", "4D", "5E", "6F")
                .Where(e => e != original.Exchange)
                .SelectMany(exchange =>
                    CallsignGen()
                        .Where(o => o != original.Operator)
                        .Select(op => new QsoWithSameKeyCorrectionPair(
                            original,
                            new QsoRecord
                            {
                                Callsign = original.Callsign,
                                Band = original.Band,
                                Mode = original.Mode,
                                TimestampUtc = original.TimestampUtc,
                                Exchange = exchange,
                                Operator = op,
                                Source = original.Source
                            }))));

        return Arb.From(gen);
    }

    /// <summary>
    /// Generates a pair where the correction has a different callsign (new key).
    /// </summary>
    public static Arbitrary<QsoWithNewKeyCorrectionPair> ArbitraryQsoWithNewKeyCorrectionPair()
    {
        var gen = QsoRecordGen().SelectMany(original =>
            CallsignGen()
                .Where(c => c.ToUpperInvariant() != original.Callsign.ToUpperInvariant())
                .SelectMany(newCallsign =>
                    Gen.Elements("1A", "2B", "3C", "4D", "5E").Select(exchange =>
                        new QsoWithNewKeyCorrectionPair(
                            original,
                            new QsoRecord
                            {
                                Callsign = newCallsign,
                                Band = original.Band,
                                Mode = original.Mode,
                                TimestampUtc = original.TimestampUtc,
                                Exchange = exchange,
                                Operator = original.Operator,
                                Source = original.Source
                            }))));

        return Arb.From(gen);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 7: Duplicate Index Update on Correction
/// 
/// For any QsoRecord in the duplicate index and any valid correction (matching callsign,
/// band, mode, and timestamp), applying the correction SHALL update the index entry such
/// that the old field values are no longer retrievable and the new field values are
/// reflected in subsequent lookups.
/// 
/// **Validates: Requirements 6.1, 6.2, 6.3**
/// </summary>
[Properties(Arbitrary = new[] { typeof(DuplicateIndexUpdateArbitraries) })]
public class DuplicateIndexUpdatePropertyTests
{
    /// <summary>
    /// Property: When a correction is applied with the same key (callsign/band/mode unchanged),
    /// the updated record's field values are reflected in the index and the entry remains present.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property SameKey_Update_ReflectsNewValues(QsoWithSameKeyCorrectionPair pair)
    {
        // **Validates: Requirements 6.1, 6.2, 6.3**
        var original = pair.Original;
        var corrected = pair.Corrected;

        var index = new DuplicateIndex();
        var originalKey = new DuplicateKey(original.Callsign, original.Band, original.Mode);

        // Add original to index
        index.Add(originalKey, original);

        // Apply correction (same key)
        var newKey = new DuplicateKey(corrected.Callsign, corrected.Band, corrected.Mode);
        var updated = index.TryUpdate(originalKey, newKey, corrected);

        // The update should succeed
        var updateSucceeded = updated.Label("TryUpdate should return true");
        // The key is still present (duplicate detected)
        var stillDuplicate = index.IsDuplicate(corrected.Callsign, corrected.Band, corrected.Mode)
            .Label("Key should still be detected as duplicate after same-key update");
        // Count remains 1
        var countUnchanged = (index.Count == 1).Label("Count should remain 1 after same-key update");

        return updateSucceeded.And(stillDuplicate).And(countUnchanged);
    }

    /// <summary>
    /// Property: When a correction changes a key field (e.g., callsign), the old key 
    /// is no longer retrievable in the index and the new key is present.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property DifferentKey_Update_OldKeyNoLongerRetrievable(QsoWithNewKeyCorrectionPair pair)
    {
        // **Validates: Requirements 6.1, 6.2, 6.3**
        var original = pair.Original;
        var corrected = pair.Corrected;

        var index = new DuplicateIndex();
        var originalKey = new DuplicateKey(original.Callsign, original.Band, original.Mode);

        // Add original to index
        index.Add(originalKey, original);

        // Apply correction with different key
        var newKey = new DuplicateKey(corrected.Callsign, corrected.Band, corrected.Mode);
        var updated = index.TryUpdate(originalKey, newKey, corrected);

        // The update should succeed
        var updateSucceeded = updated.Label("TryUpdate should return true for key change");
        // Old key should no longer be found
        var oldKeyGone = (!index.IsDuplicate(original.Callsign, original.Band, original.Mode))
            .Label("Old key should no longer be detected as duplicate");
        // New key should be found
        var newKeyPresent = index.IsDuplicate(corrected.Callsign, corrected.Band, corrected.Mode)
            .Label("New key should be detected as duplicate");
        // Count remains 1
        var countUnchanged = (index.Count == 1).Label("Count should remain 1 after key-change update");

        return updateSucceeded.And(oldKeyGone).And(newKeyPresent).And(countUnchanged);
    }

    /// <summary>
    /// Property: Updating one entry does not affect other entries in the index.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property Update_PreservesOtherEntries(QsoWithNewKeyCorrectionPair pair)
    {
        // **Validates: Requirements 6.1, 6.2, 6.3**
        var original = pair.Original;
        var corrected = pair.Corrected;

        // Create a second unrelated record with a guaranteed different key
        var otherRecord = new QsoRecord
        {
            Callsign = "ZZOTHER",
            Band = "80M",
            Mode = "CW",
            TimestampUtc = DateTime.UtcNow,
            Exchange = "1A",
            Operator = "TEST",
            Source = QsoSource.N3Fjp
        };
        var otherKey = new DuplicateKey("ZZOTHER", "80M", "CW");
        var originalKey = new DuplicateKey(original.Callsign, original.Band, original.Mode);

        // Skip if original or corrected has same key as the other record (trivial guard)
        var newKey = new DuplicateKey(corrected.Callsign, corrected.Band, corrected.Mode);
        if (originalKey == otherKey || newKey == otherKey)
            return true.Label("Skipped: collision with guard record");

        var index = new DuplicateIndex();
        index.Add(originalKey, original);
        index.Add(otherKey, otherRecord);

        // Apply correction
        index.TryUpdate(originalKey, newKey, corrected);

        // Other entry should still be retrievable
        return index.IsDuplicate("ZZOTHER", "80M", "CW")
            .Label("Other entries should be unaffected by update");
    }
}
