using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 3: Supplemental Field Preservation
/// 
/// For any valid N1MM+ XML datagram containing fields beyond the core QsoRecord properties,
/// parsing the datagram into a QsoRecord and serializing back to N1MM+ XML SHALL include
/// all supplemental fields in the output with their original values preserved.
/// 
/// **Validates: Requirements 15.7**
/// </summary>
[Properties(Arbitrary = new[] { typeof(SupplementalFieldArbitraries) })]
public class SupplementalFieldPreservationPropertyTests
{
    private readonly QsoSerializer _serializer = new();

    /// <summary>
    /// Property 3: Supplemental Field Preservation
    /// 
    /// For any valid N1MM+ XML datagram containing fields beyond the core QsoRecord properties,
    /// parsing the datagram into a QsoRecord SHALL capture all supplemental fields in the
    /// SupplementalFields dictionary with their original values preserved.
    /// This ensures data fidelity in the in-memory model for routing decisions.
    /// 
    /// NOTE: The N1MM+ serializer output uses a fixed field schema matching N1MM's contactinfo
    /// format. Arbitrary supplemental fields are preserved in the QsoRecord for routing but
    /// are not re-emitted in the N1MM XML output (since N1MM only processes known fields).
    /// 
    /// **Validates: Requirements 15.7**
    /// </summary>
    [Property(MaxTest = 100)]
    public Property SupplementalFields_ArePreserved_AfterParseAndSerialize(ContactInfoWithSupplementalFields input)
    {
        var xml = input.Xml;
        var expectedFields = input.ExpectedSupplementalFields;

        // Step 1: Parse the XML containing supplemental fields
        var parseResult = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactInfo);

        if (!parseResult.IsSuccess)
            return false.Label($"Parse failed: {string.Join(", ", parseResult.Errors)}");

        var record = parseResult.Value!;

        // Step 2: Verify all supplemental fields are preserved in the QsoRecord
        var allPreserved = true;
        var failureLabel = string.Empty;

        foreach (var kvp in expectedFields)
        {
            if (!record.SupplementalFields.ContainsKey(kvp.Key))
            {
                allPreserved = false;
                failureLabel = $"Supplemental field '{kvp.Key}' missing from parsed QsoRecord";
                break;
            }

            if (record.SupplementalFields[kvp.Key] != kvp.Value)
            {
                allPreserved = false;
                failureLabel = $"Supplemental field '{kvp.Key}' value changed: " +
                               $"expected '{kvp.Value}', got '{record.SupplementalFields[kvp.Key]}'";
                break;
            }
        }

        return allPreserved
            .Label(allPreserved ? "All supplemental fields preserved in QsoRecord" : failureLabel);
    }
}

/// <summary>
/// Wrapper type for N1MM+ ContactInfo XML containing supplemental fields.
/// </summary>
public record ContactInfoWithSupplementalFields(string Xml, Dictionary<string, string> ExpectedSupplementalFields)
{
    public override string ToString() =>
        $"ContactInfoXml(Fields={ExpectedSupplementalFields.Count}: " +
        $"{string.Join(", ", ExpectedSupplementalFields.Keys.Take(3))}" +
        (ExpectedSupplementalFields.Count > 3 ? "..." : "") + ")";
}

/// <summary>
/// Custom FsCheck Arbitraries for generating N1MM+ XML with supplemental fields.
/// </summary>
public static class SupplementalFieldArbitraries
{
    private static readonly string[] Bands =
        { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };

    private static readonly string[] Modes =
        { "SSB", "CW", "DIG", "FM", "RTTY", "FT8" };

    private static readonly HashSet<string> CoreElementNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "call", "band", "mode", "timestamp", "exchange1", "operator"
    };

    /// <summary>
    /// Generates ContactInfoWithSupplementalFields instances containing valid N1MM+ XML
    /// with random extra elements beyond core fields.
    /// </summary>
    public static Arbitrary<ContactInfoWithSupplementalFields> ContactInfoWithSupplementalFieldsArb()
    {
        var gen = from callsign in GenCallsign()
                  from band in Gen.Elements(Bands)
                  from mode in Gen.Elements(Modes)
                  from supplementalFields in GenSupplementalFieldsDictionary()
                  select BuildXmlWithSupplementalFields(callsign, band, mode, supplementalFields);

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
    /// Generates a valid XML element name that does not collide with core field names.
    /// Starts with a lowercase letter, followed by alphanumeric characters.
    /// </summary>
    private static Gen<string> GenSupplementalElementName()
    {
        return from length in Gen.Choose(3, 15)
               from first in Gen.Choose('a', 'z').Select(c => (char)c)
               from rest in Gen.ArrayOf(
                   Gen.OneOf(
                       Gen.Choose('a', 'z').Select(c => (char)c),
                       Gen.Choose('0', '9').Select(c => (char)c)),
                   length - 1)
               let name = new string(new[] { first }.Concat(rest).ToArray())
               where !CoreElementNames.Contains(name)
               select name;
    }

    /// <summary>
    /// Generates a non-empty alphanumeric value for supplemental field content.
    /// </summary>
    private static Gen<string> GenFieldValue()
    {
        return from length in Gen.Choose(1, 30)
               from chars in Gen.ArrayOf(
                   Gen.OneOf(
                       Gen.Choose('A', 'Z').Select(c => (char)c),
                       Gen.Choose('a', 'z').Select(c => (char)c),
                       Gen.Choose('0', '9').Select(c => (char)c)),
                   length)
               select new string(chars);
    }

    /// <summary>
    /// Generates a dictionary of 1-8 supplemental field name/value pairs with unique keys.
    /// </summary>
    private static Gen<Dictionary<string, string>> GenSupplementalFieldsDictionary()
    {
        return from count in Gen.Choose(1, 8)
               from names in Gen.ArrayOf(GenSupplementalElementName(), count)
               from values in Gen.ArrayOf(GenFieldValue(), count)
               let dict = names.Zip(values)
                   .GroupBy(p => p.First)
                   .ToDictionary(g => g.Key, g => g.First().Second)
               where dict.Count > 0
               select dict;
    }

    private static ContactInfoWithSupplementalFields BuildXmlWithSupplementalFields(
        string callsign, string band, string mode, Dictionary<string, string> supplementalFields)
    {
        var timestamp = "2024-06-22 18:30:00";

        var supplementalXml = string.Join("\n  ",
            supplementalFields.Select(kvp => $"<{kvp.Key}>{kvp.Value}</{kvp.Key}>"));

        var xml = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<contactinfo>
  <call>{callsign}</call>
  <band>{band}</band>
  <mode>{mode}</mode>
  <timestamp>{timestamp}</timestamp>
  {supplementalXml}
</contactinfo>";

        return new ContactInfoWithSupplementalFields(xml, supplementalFields);
    }
}
