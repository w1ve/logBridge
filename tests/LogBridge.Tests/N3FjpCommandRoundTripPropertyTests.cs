using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 2: N3FJP Command Round-Trip Integrity
///
/// For any valid N3FJP API command string (ADDQSO format), parsing it into a QsoRecord
/// and then serializing that QsoRecord back to N3FJP API command format and parsing again
/// SHALL produce a QsoRecord with identical values for all mapped fields
/// (callsign, band, mode, timestamp, exchange, operator).
///
/// **Validates: Requirements 3.1, 4.2, 15.3, 15.4, 15.5**
/// </summary>
[Properties(Arbitrary = new[] { typeof(N3FjpCommandArbitraries) })]
public class N3FjpCommandRoundTripPropertyTests
{
    private readonly QsoSerializer _serializer = new();

    /// <summary>
    /// Property 2: N3FJP Command Round-Trip Integrity
    /// parse → serialize → parse produces identical QsoRecord for all mapped fields.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property ParseSerializeParseProducesIdenticalRecord(N3FjpAddQsoCommand command)
    {
        // First parse: command string → QsoRecord
        var firstParseResult = _serializer.ParseN3FjpCommand(command.Value);

        if (!firstParseResult.IsSuccess)
        {
            return false.Label($"First parse failed for: {command.Value}. Errors: {string.Join("; ", firstParseResult.Errors)}");
        }

        var firstRecord = firstParseResult.Value!;

        // Serialize: QsoRecord → command string
        var serialized = _serializer.SerializeToN3FjpFieldFormat(firstRecord, N3FjpCommandType.AddQso);

        // Second parse: command string → QsoRecord
        var secondParseResult = _serializer.ParseN3FjpCommand(serialized);

        if (!secondParseResult.IsSuccess)
        {
            return false.Label($"Second parse failed for: {serialized}. Errors: {string.Join("; ", secondParseResult.Errors)}");
        }

        var secondRecord = secondParseResult.Value!;

        // All mapped fields must be identical after round-trip
        return (firstRecord.Callsign == secondRecord.Callsign)
            .Label($"Callsign: '{firstRecord.Callsign}' vs '{secondRecord.Callsign}'")
            .And((firstRecord.Band == secondRecord.Band)
                .Label($"Band: '{firstRecord.Band}' vs '{secondRecord.Band}'"))
            .And((firstRecord.Mode == secondRecord.Mode)
                .Label($"Mode: '{firstRecord.Mode}' vs '{secondRecord.Mode}'"))
            .And((firstRecord.TimestampUtc == secondRecord.TimestampUtc)
                .Label($"Timestamp: '{firstRecord.TimestampUtc}' vs '{secondRecord.TimestampUtc}'"))
            .And((firstRecord.Operator == secondRecord.Operator)
                .Label($"Operator: '{firstRecord.Operator}' vs '{secondRecord.Operator}'"))
            .And(ExchangeFieldsEqual(firstRecord.ExchangeFields, secondRecord.ExchangeFields)
                .Label("ExchangeFields mismatch"));
    }

    private static bool ExchangeFieldsEqual(
        Dictionary<string, string> first,
        Dictionary<string, string> second)
    {
        if (first.Count != second.Count) return false;

        foreach (var kvp in first)
        {
            if (!second.TryGetValue(kvp.Key, out var value) || value != kvp.Value)
                return false;
        }

        return true;
    }
}

/// <summary>
/// Wrapper type for a well-formed N3FJP ADDQSO command string.
/// </summary>
public record N3FjpAddQsoCommand(string Value)
{
    public override string ToString() => Value;
}

/// <summary>
/// Custom FsCheck Arbitraries for generating well-formed N3FJP ADDQSO command strings.
/// </summary>
public static class N3FjpCommandArbitraries
{
    // Valid amateur radio bands
    private static readonly string[] Bands =
        { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M", "70CM" };

    // Valid modes
    private static readonly string[] Modes = { "SSB", "CW", "DIG", "FM", "RTTY", "FT8", "FT4" };

    // ARRL sections
    private static readonly string[] Sections =
    {
        "CT", "EMA", "ME", "NH", "RI", "VT", "WMA", "ENY", "NLI", "NNJ", "SNJ",
        "WNY", "DE", "EPA", "MDC", "WPA", "AL", "GA", "KY", "NC", "NFL", "SC",
        "SFL", "WCF", "TN", "VA", "PR", "VI"
    };

    /// <summary>
    /// Generates a well-formed N3FJP ADDQSO command string with all required
    /// and optional mapped fields.
    /// </summary>
    public static Arbitrary<N3FjpAddQsoCommand> N3FjpAddQsoCommandArb()
    {
        var gen = from callsign in GenCallsign()
                  from band in Gen.Elements(Bands)
                  from mode in Gen.Elements(Modes)
                  from date in GenDate()
                  from time in GenTime()
                  from op in GenOperator()
                  from cls in GenExchangeClass()
                  from sect in GenSection()
                  select BuildAddQsoCommand(callsign, band, mode, date, time, op, cls, sect);

        return gen.ToArbitrary();
    }

    /// <summary>
    /// Generates a valid callsign: 1-12 uppercase alphanumeric characters.
    /// Ham callsigns typically include letters and digits (e.g., W1ABC, K2XYZ).
    /// </summary>
    private static Gen<string> GenCallsign()
    {
        return from length in Gen.Choose(1, 12)
               from chars in Gen.ArrayOf(
                   Gen.OneOf(
                       Gen.Choose('A', 'Z').Select(c => (char)c),
                       Gen.Choose('0', '9').Select(c => (char)c)),
                   length)
               select new string(chars);
    }

    /// <summary>
    /// Generates a valid N3FJP date string in MM/dd/yyyy format.
    /// </summary>
    private static Gen<string> GenDate()
    {
        return from year in Gen.Choose(2000, 2030)
               from month in Gen.Choose(1, 12)
               from day in Gen.Choose(1, 28) // Use 28 to avoid invalid dates
               select $"{month:D2}/{day:D2}/{year:D4}";
    }

    /// <summary>
    /// Generates a valid N3FJP time string in HHmm format.
    /// </summary>
    private static Gen<string> GenTime()
    {
        return from hour in Gen.Choose(0, 23)
               from minute in Gen.Choose(0, 59)
               select $"{hour:D2}{minute:D2}";
    }

    /// <summary>
    /// Generates an optional operator callsign (may be empty).
    /// </summary>
    private static Gen<string> GenOperator()
    {
        return Gen.Frequency(
            (3, GenCallsign()),
            (1, Gen.Constant(string.Empty)));
    }

    /// <summary>
    /// Generates an optional exchange class value (e.g., "3A", "2B").
    /// </summary>
    private static Gen<string> GenExchangeClass()
    {
        return Gen.Frequency(
            (3, from num in Gen.Choose(1, 9)
                from letter in Gen.Elements('A', 'B', 'C', 'D', 'E', 'F')
                select $"{num}{letter}"),
            (1, Gen.Constant(string.Empty)));
    }

    /// <summary>
    /// Generates an optional ARRL section value.
    /// </summary>
    private static Gen<string> GenSection()
    {
        return Gen.Frequency(
            (3, Gen.Elements(Sections)),
            (1, Gen.Constant(string.Empty)));
    }

    private static N3FjpAddQsoCommand BuildAddQsoCommand(
        string callsign, string band, string mode,
        string date, string time,
        string op, string cls, string sect)
    {
        var parts = new List<string>
        {
            "<command:ADDQSO>",
            $"<xcall:{callsign}>",
            $"<xband:{band}>",
            $"<xmode:{mode}>",
            $"<xdate:{date}>",
            $"<xtime:{time}>"
        };

        if (!string.IsNullOrEmpty(cls))
            parts.Add($"<xclass:{cls}>");

        if (!string.IsNullOrEmpty(sect))
            parts.Add($"<xsect:{sect}>");

        if (!string.IsNullOrEmpty(op))
            parts.Add($"<xoperator:{op}>");

        return new N3FjpAddQsoCommand(string.Join(" ", parts));
    }
}
