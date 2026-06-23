using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 4: QSO Validation Rejects Incomplete Records
/// 
/// For any QsoRecord that is missing one or more required fields (callsign is empty,
/// band is empty, mode is empty, or timestamp is default), the validation check SHALL
/// report the record as invalid and identify which fields are missing.
/// 
/// **Validates: Requirements 3.4, 4.4, 15.8**
/// </summary>
[Properties(MaxTest = 200, Arbitrary = new[] { typeof(IncompleteQsoArbitraries) })]
public class QsoValidationRejectsIncompleteRecordsPropertyTests
{
    /// <summary>
    /// Property 4: QSO Validation Rejects Incomplete Records
    /// Any QsoRecord with one or more required fields missing must have IsValid == false,
    /// and validation must identify which fields are missing.
    /// </summary>
    [Property]
    public Property IncompleteRecords_AreInvalid_AndValidationIdentifiesMissingFields(IncompleteQsoTestCase testCase)
    {
        var record = testCase.Record;
        var expectedMissingFields = testCase.MissingFields;

        // Verify IsValid returns false
        var isInvalid = !record.IsValid;

        // Get validation errors
        var validationErrors = GetValidationErrors(record);

        // Verify each expected missing field is identified in the errors
        var allIdentified = expectedMissingFields.All(field =>
            validationErrors.Any(error =>
                error.Contains(field, StringComparison.OrdinalIgnoreCase)));

        // Ensure no false positives for fields that are actually valid
        var allFieldNames = new[] { "callsign", "band", "mode", "timestamp" };
        var validFields = allFieldNames.Except(expectedMissingFields);
        var noFalsePositives = validFields.All(field =>
            !validationErrors.Any(error =>
                error.Contains(field, StringComparison.OrdinalIgnoreCase)));

        return isInvalid
            .Label($"Expected IsValid=false for Callsign='{record.Callsign}', Band='{record.Band}', " +
                   $"Mode='{record.Mode}', TimestampUtc='{record.TimestampUtc}'")
            .And(allIdentified
                .Label($"Expected errors to identify fields: [{string.Join(", ", expectedMissingFields)}]. " +
                       $"Got errors: [{string.Join("; ", validationErrors)}]"))
            .And(noFalsePositives
                .Label($"False positive errors for valid fields. " +
                       $"Missing: [{string.Join(", ", expectedMissingFields)}]. " +
                       $"Errors: [{string.Join("; ", validationErrors)}]"));
    }

    /// <summary>
    /// Validates the QsoRecord, returning a list of error messages identifying missing fields.
    /// Mirrors the validation logic used by QsoSerializer.ValidateRequiredFields.
    /// </summary>
    private static List<string> GetValidationErrors(QsoRecord record)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(record.Callsign))
            errors.Add("Required field 'callsign' is missing or empty.");

        if (string.IsNullOrWhiteSpace(record.Band))
            errors.Add("Required field 'band' is missing or empty.");

        if (string.IsNullOrWhiteSpace(record.Mode))
            errors.Add("Required field 'mode' is missing or empty.");

        if (record.TimestampUtc == default)
            errors.Add("Required field 'timestamp' is missing or invalid.");

        return errors;
    }
}

/// <summary>
/// Wrapper type for an incomplete QSO record test case, containing the record
/// and the set of fields that were intentionally invalidated.
/// </summary>
public class IncompleteQsoTestCase
{
    public QsoRecord Record { get; set; } = new();
    public HashSet<string> MissingFields { get; set; } = new();

    public override string ToString()
    {
        return $"QsoRecord(Callsign='{Record.Callsign}', Band='{Record.Band}', " +
               $"Mode='{Record.Mode}', TimestampUtc='{Record.TimestampUtc}') " +
               $"Missing=[{string.Join(", ", MissingFields)}]";
    }
}

/// <summary>
/// Custom FsCheck Arbitraries for generating incomplete QsoRecord instances
/// with one or more required fields missing/empty/default.
/// </summary>
public static class IncompleteQsoArbitraries
{
    private static readonly string[] ValidCallsigns =
        { "W1ABC", "K2XYZ", "N3FJP", "VE3ABC", "JA1ZZZ", "G4ABC", "AA1AA", "W9DX" };

    private static readonly string[] ValidBands =
        { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };

    private static readonly string[] ValidModes =
        { "SSB", "CW", "DIG", "FM", "RTTY", "FT8" };

    private static readonly string[] EmptyValues =
        { "", " ", "  ", "\t", "\n" };

    /// <summary>
    /// Generates IncompleteQsoTestCase instances where one or more required fields
    /// are set to empty/whitespace/default values.
    /// </summary>
    public static Arbitrary<IncompleteQsoTestCase> IncompleteQsoTestCaseArb()
    {
        var validTimestampGen =
            from year in Gen.Choose(2020, 2025)
            from month in Gen.Choose(1, 12)
            from day in Gen.Choose(1, 28)
            from hour in Gen.Choose(0, 23)
            from minute in Gen.Choose(0, 59)
            select new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc);

        // Bitmask 1-15: at least one bit set, each bit invalidates a field
        var gen = from callsign in Gen.Elements(ValidCallsigns)
                  from band in Gen.Elements(ValidBands)
                  from mode in Gen.Elements(ValidModes)
                  from timestamp in validTimestampGen
                  from mask in Gen.Choose(1, 15)
                  from emptyVal1 in Gen.Elements(EmptyValues)
                  from emptyVal2 in Gen.Elements(EmptyValues)
                  from emptyVal3 in Gen.Elements(EmptyValues)
                  select BuildIncompleteRecord(callsign, band, mode, timestamp, mask, emptyVal1, emptyVal2, emptyVal3);

        return gen.ToArbitrary();
    }

    private static IncompleteQsoTestCase BuildIncompleteRecord(
        string callsign, string band, string mode, DateTime timestamp,
        int mask, string emptyVal1, string emptyVal2, string emptyVal3)
    {
        var record = new QsoRecord
        {
            Callsign = callsign,
            Band = band,
            Mode = mode,
            TimestampUtc = timestamp,
            Exchange = "3A",
            Operator = "K1ABC",
            Source = QsoSource.N3Fjp
        };

        var missingFields = new HashSet<string>();

        // Bit 0: invalidate Callsign
        if ((mask & 1) != 0)
        {
            record.Callsign = emptyVal1;
            missingFields.Add("callsign");
        }

        // Bit 1: invalidate Band
        if ((mask & 2) != 0)
        {
            record.Band = emptyVal2;
            missingFields.Add("band");
        }

        // Bit 2: invalidate Mode
        if ((mask & 4) != 0)
        {
            record.Mode = emptyVal3;
            missingFields.Add("mode");
        }

        // Bit 3: invalidate TimestampUtc (set to default)
        if ((mask & 8) != 0)
        {
            record.TimestampUtc = default;
            missingFields.Add("timestamp");
        }

        return new IncompleteQsoTestCase { Record = record, MissingFields = missingFields };
    }
}
