using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;

namespace LogBridge.Tests;

public class QsoSerializerTests
{
    private readonly QsoSerializer _serializer = new();

    #region N1MM+ ContactInfo Parsing

    [Fact]
    public void ParseN1MmXml_ValidContactInfo_ReturnsSuccessWithCorrectFields()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <contactinfo>
                <call>W1ABC</call>
                <band>20M</band>
                <mode>SSB</mode>
                <timestamp>2024-06-22 18:30:00</timestamp>
                <exchange1>3A</exchange1>
                <operator>K1XYZ</operator>
            </contactinfo>
            """;

        var result = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactInfo);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("W1ABC", result.Value.Callsign);
        Assert.Equal("20M", result.Value.Band);
        Assert.Equal("SSB", result.Value.Mode);
        Assert.Equal(new DateTime(2024, 6, 22, 18, 30, 0, DateTimeKind.Utc), result.Value.TimestampUtc);
        Assert.Equal("3A", result.Value.Exchange);
        Assert.Equal("K1XYZ", result.Value.Operator);
        Assert.Equal(QsoSource.N1Mm, result.Value.Source);
    }

    #endregion

    #region N1MM+ ContactReplace Parsing

    [Fact]
    public void ParseN1MmXml_ValidContactReplace_ReturnsSuccessWithCorrectFields()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <contactreplace>
                <call>W1ABC</call>
                <band>20M</band>
                <mode>SSB</mode>
                <timestamp>2024-06-22 18:30:00</timestamp>
                <exchange1>4A</exchange1>
                <operator>K1XYZ</operator>
            </contactreplace>
            """;

        var result = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactReplace);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("W1ABC", result.Value.Callsign);
        Assert.Equal("20M", result.Value.Band);
        Assert.Equal("SSB", result.Value.Mode);
        Assert.Equal("4A", result.Value.Exchange);
        Assert.Equal("K1XYZ", result.Value.Operator);
    }

    #endregion

    #region N1MM+ ContactDelete Parsing

    [Fact]
    public void ParseN1MmXml_ValidContactDelete_ReturnsSuccessWithCorrectFields()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <contactdelete>
                <call>W1ABC</call>
                <band>20M</band>
                <mode>SSB</mode>
                <timestamp>2024-06-22 18:30:00</timestamp>
            </contactdelete>
            """;

        var result = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactDelete);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("W1ABC", result.Value.Callsign);
        Assert.Equal("20M", result.Value.Band);
        Assert.Equal("SSB", result.Value.Mode);
        Assert.Equal(new DateTime(2024, 6, 22, 18, 30, 0, DateTimeKind.Utc), result.Value.TimestampUtc);
    }

    #endregion

    #region Invalid XML Input

    [Fact]
    public void ParseN1MmXml_MalformedXml_ReturnsFailure()
    {
        var xml = "<contactinfo><call>W1ABC<band>20M</band></contactinfo>";

        var result = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactInfo);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Errors);
        Assert.Contains(result.Errors, e => e.Contains("XML parsing failed"));
    }

    [Fact]
    public void ParseN1MmXml_MissingRequiredTags_ReturnsFailureWithErrors()
    {
        // Missing call and band elements
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <contactinfo>
                <mode>SSB</mode>
                <timestamp>2024-06-22 18:30:00</timestamp>
            </contactinfo>
            """;

        var result = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactInfo);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Contains("callsign"));
        Assert.Contains(result.Errors, e => e.Contains("band"));
    }

    [Fact]
    public void ParseN1MmXml_EmptyInput_ReturnsFailure()
    {
        var result = _serializer.ParseN1MmXml("", N1MmMessageType.ContactInfo);

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void ParseN1MmXml_WrongRootElement_ReturnsFailure()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <radioinfo>
                <call>W1ABC</call>
            </radioinfo>
            """;

        var result = _serializer.ParseN1MmXml(xml, N1MmMessageType.ContactInfo);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Contains("Expected root element"));
    }

    #endregion

    #region N3FJP ADDQSO Command Parsing

    [Fact]
    public void ParseN3FjpCommand_ValidAddQso_ReturnsSuccessWithCorrectFields()
    {
        var command = "<command:ADDQSO> <xcall:W1ABC> <xband:20M> <xmode:SSB> <xdate:06/22/2024> <xtime:1830> <xclass:3A> <xsect:CT> <xoperator:K1XYZ>";

        var result = _serializer.ParseN3FjpCommand(command);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("W1ABC", result.Value.Callsign);
        Assert.Equal("20M", result.Value.Band);
        Assert.Equal("SSB", result.Value.Mode);
        Assert.Equal(new DateTime(2024, 6, 22, 18, 30, 0, DateTimeKind.Utc), result.Value.TimestampUtc);
        Assert.Equal("3A", result.Value.ExchangeFields["class"]);
        Assert.Equal("CT", result.Value.ExchangeFields["section"]);
        Assert.Equal("K1XYZ", result.Value.Operator);
        Assert.Equal(QsoSource.N3Fjp, result.Value.Source);
    }

    #endregion

    #region N3FJP Missing Required Fields

    [Fact]
    public void ParseN3FjpCommand_MissingRequiredFields_ReturnsValidationError()
    {
        // Missing xcall and xband
        var command = "<command:ADDQSO> <xmode:SSB> <xdate:06/22/2024> <xtime:1830>";

        var result = _serializer.ParseN3FjpCommand(command);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Contains("callsign"));
        Assert.Contains(result.Errors, e => e.Contains("band"));
    }

    [Fact]
    public void ParseN3FjpCommand_EmptyInput_ReturnsFailure()
    {
        var result = _serializer.ParseN3FjpCommand("");

        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void ParseN3FjpCommand_NoFieldValuePairs_ReturnsFailure()
    {
        var result = _serializer.ParseN3FjpCommand("just random text with no fields");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Contains("No valid <field:value> pairs"));
    }

    #endregion

    #region Serialization Output Format

    [Fact]
    public void SerializeToN1MmXml_ContactInfo_ProducesExpectedFormat()
    {
        var record = new QsoRecord
        {
            Callsign = "W1ABC",
            Band = "20M",
            Mode = "SSB",
            TimestampUtc = new DateTime(2024, 6, 22, 18, 30, 0, DateTimeKind.Utc),
            Exchange = "3A",
            Operator = "K1XYZ"
        };

        var xml = _serializer.SerializeToN1MmXml(record, N1MmMessageType.ContactInfo);

        Assert.Contains("<contactinfo>", xml);
        Assert.Contains("<call>W1ABC</call>", xml);
        // Band is converted to N1MM MHz format: "20M" → "14"
        Assert.Contains("<band>14</band>", xml);
        // Mode SSB maps to USB in N1MM
        Assert.Contains("<mode>USB</mode>", xml);
        Assert.Contains("<timestamp>2024-06-22 18:30:00</timestamp>", xml);
        Assert.Contains("<exchange1>3A</exchange1>", xml);
        Assert.Contains("<operator>K1XYZ</operator>", xml);
        // Critical N1MM fields must be present
        Assert.Contains("<IsOriginal>True</IsOriginal>", xml);
        Assert.Contains("<mycall>", xml);
        Assert.Contains("<rxfreq>", xml);
        Assert.Contains("<txfreq>", xml);
        Assert.Contains("<IsClaimedQso>1</IsClaimedQso>", xml);
        Assert.Contains("<NetBiosName>", xml);
        Assert.Contains("<StationName>", xml);
    }

    [Fact]
    public void SerializeToN3FjpCommand_AddQso_ProducesExpectedFormat()
    {
        var record = new QsoRecord
        {
            Callsign = "W1ABC",
            Band = "20M",
            Mode = "SSB",
            TimestampUtc = new DateTime(2024, 6, 22, 18, 30, 0, DateTimeKind.Utc),
            Operator = "K1XYZ",
            ExchangeFields = new Dictionary<string, string>
            {
                ["class"] = "3A",
                ["section"] = "CT"
            }
        };

        var output = _serializer.SerializeToN3FjpFieldFormat(record, N3FjpCommandType.AddQso);

        Assert.Contains("<command:ADDQSO>", output);
        Assert.Contains("<xcall:W1ABC>", output);
        Assert.Contains("<xband:20M>", output);
        Assert.Contains("<xmode:SSB>", output);
        Assert.Contains("<xdate:06/22/2024>", output);
        Assert.Contains("<xtime:1830>", output);
        Assert.Contains("<xclass:3A>", output);
        Assert.Contains("<xsect:CT>", output);
        Assert.Contains("<xoperator:K1XYZ>", output);
    }

    #endregion
}
