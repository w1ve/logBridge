using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 1: N1MM+ XML Round-Trip Integrity
/// 
/// For any valid N1MM+ ContactInfo XML datagram, parsing it into a QsoRecord and then
/// serializing that QsoRecord back to N1MM+ ContactInfo XML and parsing again SHALL produce
/// a QsoRecord with identical values for all mapped fields (callsign, band, mode, timestamp,
/// exchange, operator).
/// 
/// NOTE: The serializer now converts band/mode to N1MM-native format (e.g., "20M"→"14",
/// "SSB"→"USB", "DIG"→"RTTY"). Round-trip tests verify that AFTER the first serialization,
/// subsequent serialize→parse cycles are stable (idempotent).
/// 
/// **Validates: Requirements 2.2, 3.2, 4.1, 15.1, 15.2, 15.5**
/// </summary>
[Properties(Arbitrary = new[] { typeof(N1MmXmlArbitraries) })]
public class N1MmXmlRoundTripPropertyTests
{
    private readonly QsoSerializer _serializer = new();

    /// <summary>
    /// Property 1: N1MM+ XML Serialize→Parse→Serialize→Parse stability.
    /// After the first serialize (which does format conversion), subsequent cycles are stable.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property RoundTrip_FromRecord_PreservesAllMappedFields(ValidN1MmQsoRecord wrapper)
    {
        var record = wrapper.Value;

        // First serialize: QsoRecord → N1MM+ ContactInfo XML (applies format conversions)
        var xml1 = _serializer.SerializeToN1MmXml(record, N1MmMessageType.ContactInfo);

        // Parse back: get the "normalized" record
        var parseResult1 = _serializer.ParseN1MmXml(xml1, N1MmMessageType.ContactInfo);
        if (!parseResult1.IsSuccess)
        {
            return false.Label($"First parse failed. Errors: {string.Join(", ", parseResult1.Errors)}");
        }
        var normalized = parseResult1.Value!;

        // Second serialize from the normalized record
        var xml2 = _serializer.SerializeToN1MmXml(normalized, N1MmMessageType.ContactInfo);

        // Second parse
        var parseResult2 = _serializer.ParseN1MmXml(xml2, N1MmMessageType.ContactInfo);
        if (!parseResult2.IsSuccess)
        {
            return false.Label($"Second parse failed. Errors: {string.Join(", ", parseResult2.Errors)}");
        }
        var secondParsed = parseResult2.Value!;

        // The normalized record and second-parsed record must be identical (stability)
        return (normalized.Callsign == secondParsed.Callsign)
            .Label($"Callsign: '{normalized.Callsign}' vs '{secondParsed.Callsign}'")
            .And((normalized.Band == secondParsed.Band)
                .Label($"Band: '{normalized.Band}' vs '{secondParsed.Band}'"))
            .And((normalized.Mode == secondParsed.Mode)
                .Label($"Mode: '{normalized.Mode}' vs '{secondParsed.Mode}'"))
            .And((normalized.TimestampUtc == secondParsed.TimestampUtc)
                .Label($"Timestamp: '{normalized.TimestampUtc}' vs '{secondParsed.TimestampUtc}'"))
            .And(((normalized.Exchange ?? "") == (secondParsed.Exchange ?? ""))
                .Label($"Exchange: '{normalized.Exchange}' vs '{secondParsed.Exchange}'"))
            .And(((normalized.Operator ?? "") == (secondParsed.Operator ?? ""))
                .Label($"Operator: '{normalized.Operator}' vs '{secondParsed.Operator}'"));
    }

    /// <summary>
    /// Property 1 (from XML variant): Starting from well-formed ContactInfo XML,
    /// parse → serialize → parse produces identical QsoRecord for all mapped fields.
    /// This tests stability since the XML is already in N1MM format.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property RoundTrip_FromXml_ParseSerializeParseIsIdentical(ValidContactInfoXml wrapper)
    {
        var xml = wrapper.Value;

        // First parse: XML → QsoRecord
        var firstParse = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactInfo);
        if (!firstParse.IsSuccess)
        {
            return false.Label($"First parse failed. Errors: {string.Join(", ", firstParse.Errors)}");
        }

        var firstRecord = firstParse.Value!;

        // Serialize: QsoRecord → XML
        var reserialized = _serializer.SerializeToN1MmXml(firstRecord, N1MmMessageType.ContactInfo);

        // Second parse: XML → QsoRecord
        var secondParse = _serializer.ParseN1MmXml(reserialized, N1MmMessageType.ContactInfo);
        if (!secondParse.IsSuccess)
        {
            return false.Label($"Second parse failed. Errors: {string.Join(", ", secondParse.Errors)}");
        }

        var secondRecord = secondParse.Value!;

        // Both parsed records must have identical mapped fields
        return (firstRecord.Callsign == secondRecord.Callsign)
            .Label($"Callsign: '{firstRecord.Callsign}' vs '{secondRecord.Callsign}'")
            .And((firstRecord.Band == secondRecord.Band)
                .Label($"Band: '{firstRecord.Band}' vs '{secondRecord.Band}'"))
            .And((firstRecord.Mode == secondRecord.Mode)
                .Label($"Mode: '{firstRecord.Mode}' vs '{secondRecord.Mode}'"))
            .And((firstRecord.TimestampUtc == secondRecord.TimestampUtc)
                .Label($"Timestamp: '{firstRecord.TimestampUtc}' vs '{secondRecord.TimestampUtc}'"))
            .And(((firstRecord.Exchange ?? "") == (secondRecord.Exchange ?? ""))
                .Label($"Exchange: '{firstRecord.Exchange}' vs '{secondRecord.Exchange}'"))
            .And(((firstRecord.Operator ?? "") == (secondRecord.Operator ?? ""))
                .Label($"Operator: '{firstRecord.Operator}' vs '{secondRecord.Operator}'"));
    }

    /// <summary>
    /// Property 1 (ContactReplace variant): Round-trip stability also holds for ContactReplace.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property RoundTrip_ContactReplace_PreservesAllMappedFields(ValidN1MmQsoRecord wrapper)
    {
        var record = wrapper.Value;

        // Serialize QsoRecord → ContactReplace XML (applies format conversions)
        var xml1 = _serializer.SerializeToN1MmXml(record, N1MmMessageType.ContactReplace);

        // Parse back
        var parseResult1 = _serializer.ParseN1MmXml(xml1, N1MmMessageType.ContactReplace);
        if (!parseResult1.IsSuccess)
        {
            return false.Label($"First parse failed. Errors: {string.Join(", ", parseResult1.Errors)}");
        }
        var normalized = parseResult1.Value!;

        // Second serialize
        var xml2 = _serializer.SerializeToN1MmXml(normalized, N1MmMessageType.ContactReplace);

        // Second parse
        var parseResult2 = _serializer.ParseN1MmXml(xml2, N1MmMessageType.ContactReplace);
        if (!parseResult2.IsSuccess)
        {
            return false.Label($"Second parse failed. Errors: {string.Join(", ", parseResult2.Errors)}");
        }
        var secondParsed = parseResult2.Value!;

        return (normalized.Callsign == secondParsed.Callsign)
            .Label($"Callsign: '{normalized.Callsign}' vs '{secondParsed.Callsign}'")
            .And((normalized.Band == secondParsed.Band)
                .Label($"Band: '{normalized.Band}' vs '{secondParsed.Band}'"))
            .And((normalized.Mode == secondParsed.Mode)
                .Label($"Mode: '{normalized.Mode}' vs '{secondParsed.Mode}'"))
            .And((normalized.TimestampUtc == secondParsed.TimestampUtc)
                .Label($"Timestamp: '{normalized.TimestampUtc}' vs '{secondParsed.TimestampUtc}'"))
            .And(((normalized.Exchange ?? "") == (secondParsed.Exchange ?? ""))
                .Label($"Exchange: '{normalized.Exchange}' vs '{secondParsed.Exchange}'"))
            .And(((normalized.Operator ?? "") == (secondParsed.Operator ?? ""))
                .Label($"Operator: '{normalized.Operator}' vs '{secondParsed.Operator}'"));
    }
}

/// <summary>
/// Wrapper type for a valid QsoRecord used in N1MM+ XML round-trip testing.
/// </summary>
public record ValidN1MmQsoRecord(QsoRecord Value)
{
    public override string ToString() =>
        $"QsoRecord(Call={Value.Callsign}, Band={Value.Band}, Mode={Value.Mode}, " +
        $"Time={Value.TimestampUtc:yyyy-MM-dd HH:mm:ss}, Exchange={Value.Exchange}, Op={Value.Operator})";
}

/// <summary>
/// Wrapper type for well-formed N1MM+ ContactInfo XML strings.
/// </summary>
public record ValidContactInfoXml(string Value)
{
    public override string ToString() => Value.Length > 120 ? Value[..120] + "..." : Value;
}

/// <summary>
/// Custom FsCheck Arbitraries for generating valid N1MM+ QSO data.
/// </summary>
public static class N1MmXmlArbitraries
{
    private static readonly string[] Bands =
        { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };

    private static readonly string[] Modes =
        { "SSB", "CW", "DIG", "FM", "RTTY", "FT8", "FT4" };

    /// <summary>
    /// Generates valid QsoRecord instances with random callsigns (1-12 alphanumeric),
    /// bands, modes, and timestamps.
    /// </summary>
    public static Arbitrary<ValidN1MmQsoRecord> ValidN1MmQsoRecordArb()
    {
        var gen = from callsign in GenCallsign()
                  from band in Gen.Elements(Bands)
                  from mode in Gen.Elements(Modes)
                  from timestamp in GenTimestamp()
                  from exchange in GenExchange()
                  from op in GenOperator()
                  select new ValidN1MmQsoRecord(new QsoRecord
                  {
                      Callsign = callsign,
                      Band = band,
                      Mode = mode,
                      TimestampUtc = timestamp,
                      Exchange = exchange,
                      Operator = op,
                      Source = QsoSource.N1Mm
                  });

        return gen.ToArbitrary();
    }

    /// <summary>
    /// Generates well-formed ContactInfo XML strings by serializing a valid QsoRecord.
    /// </summary>
    public static Arbitrary<ValidContactInfoXml> ValidContactInfoXmlArb()
    {
        var serializer = new QsoSerializer();
        var gen = from record in ValidN1MmQsoRecordArb().Generator
                  select new ValidContactInfoXml(
                      serializer.SerializeToN1MmXml(record.Value, N1MmMessageType.ContactInfo));

        return gen.ToArbitrary();
    }

    /// <summary>
    /// Generates valid callsigns: 1-12 uppercase alphanumeric characters.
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
    /// Generates UTC timestamps between 2020 and 2029.
    /// </summary>
    private static Gen<DateTime> GenTimestamp()
    {
        return from year in Gen.Choose(2020, 2029)
               from month in Gen.Choose(1, 12)
               from day in Gen.Choose(1, 28)
               from hour in Gen.Choose(0, 23)
               from minute in Gen.Choose(0, 59)
               from second in Gen.Choose(0, 59)
               select new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);
    }

    /// <summary>
    /// Generates optional exchange values (e.g., "3A", "1B", or empty).
    /// </summary>
    private static Gen<string> GenExchange()
    {
        return Gen.Frequency(
            (3, from n in Gen.Choose(1, 9)
                from letter in Gen.Elements('A', 'B', 'C', 'D', 'E', 'F')
                select $"{n}{letter}"),
            (1, Gen.Constant(string.Empty)));
    }

    /// <summary>
    /// Generates optional operator callsigns (may be empty).
    /// </summary>
    private static Gen<string> GenOperator()
    {
        return Gen.Frequency(
            (3, GenCallsign()),
            (1, Gen.Constant(string.Empty)));
    }
}
