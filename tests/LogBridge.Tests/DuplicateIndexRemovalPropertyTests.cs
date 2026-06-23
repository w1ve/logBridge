using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 8: Duplicate Index Removal on Deletion
/// Validates: Requirements 7.1, 7.2, 7.4
///
/// For any QsoRecord in the duplicate index, issuing a deletion for that record's key
/// (callsign, band, mode) SHALL remove it from the index such that a subsequent QSO
/// with the same key is no longer detected as a duplicate.
/// </summary>
[Properties(Arbitrary = new[] { typeof(DuplicateIndexRemovalArbitraries) })]
public class DuplicateIndexRemovalPropertyTests
{
    /// <summary>
    /// Property 8: Duplicate Index Removal on Deletion
    /// Generate a QsoRecord, add to index, remove by key.
    /// Test: subsequent lookup with same key returns not-duplicate.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property AddThenRemove_SubsequentLookup_ReturnsNotDuplicate(RemovalTestInput input)
    {
        var index = new DuplicateIndex();
        var record = new QsoRecord
        {
            Callsign = input.Callsign,
            Band = input.Band,
            Mode = input.Mode,
            TimestampUtc = DateTime.UtcNow,
            Source = QsoSource.N3Fjp
        };

        var key = new DuplicateKey(input.Callsign, input.Band, input.Mode);

        // Add the record to the index
        index.Add(key, record);

        // Verify it is detected as duplicate before removal
        var isDuplicateBeforeRemoval = index.IsDuplicate(input.Callsign, input.Band, input.Mode);

        // Remove by key
        var removeResult = index.Remove(key);

        // Subsequent lookup should return not-duplicate
        var isDuplicateAfterRemoval = index.IsDuplicate(input.Callsign, input.Band, input.Mode);

        var allConditionsMet = isDuplicateBeforeRemoval && removeResult && !isDuplicateAfterRemoval;

        return allConditionsMet.ToProperty()
            .Label($"Before removal is duplicate: {isDuplicateBeforeRemoval}")
            .Label($"Remove succeeded: {removeResult}")
            .Label($"After removal is NOT duplicate: {!isDuplicateAfterRemoval}");
    }
}

/// <summary>
/// Wrapper type for duplicate index removal test inputs.
/// </summary>
public record RemovalTestInput(string Callsign, string Band, string Mode)
{
    public override string ToString() => $"Callsign: {Callsign}, Band: {Band}, Mode: {Mode}";
}

/// <summary>
/// Custom Arbitrary generators for duplicate index removal property tests.
/// </summary>
public static class DuplicateIndexRemovalArbitraries
{
    private static readonly string[] Bands = { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };
    private static readonly string[] Modes = { "SSB", "CW", "DIG", "FM", "RTTY" };
    private static readonly char[] CallsignChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".ToCharArray();

    /// <summary>
    /// Generates valid RemovalTestInput instances with random callsigns, bands, and modes.
    /// </summary>
    public static Arbitrary<RemovalTestInput> RemovalTestInputArb()
    {
        var gen = from callsign in GenCallsign()
                  from band in Gen.Elements(Bands)
                  from mode in Gen.Elements(Modes)
                  select new RemovalTestInput(callsign, band, mode);

        return gen.ToArbitrary();
    }

    /// <summary>
    /// Generates valid callsigns (1-12 alphanumeric characters).
    /// </summary>
    private static Gen<string> GenCallsign()
    {
        return from length in Gen.Choose(1, 12)
               from chars in Gen.ArrayOf(Gen.Elements(CallsignChars), length)
               select new string(chars);
    }
}
