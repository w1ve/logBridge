using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Unit tests for Desktop Chat Client testable logic:
/// - PrivateMessageParser edge cases
/// - FieldExtractor helpers (N3FJP field extraction, XML element extraction)
/// Requirements: 16.1
/// </summary>
public class ChatClientTests
{
    #region PrivateMessageParser Tests

    [Fact]
    public void Parse_ValidPrivateMessage_ExtractsTargetAndContent()
    {
        // "/W1ABC Hello" → target="W1ABC", content="Hello"
        var result = PrivateMessageParser.Parse("/W1ABC Hello");

        Assert.NotNull(result);
        Assert.Equal("W1ABC", result!.Target);
        Assert.Equal("Hello", result.Content);
    }

    [Fact]
    public void Parse_SingleCharCallsign_ExtractsCorrectly()
    {
        // "/A message with spaces" → target="A", content="message with spaces"
        var result = PrivateMessageParser.Parse("/A message with spaces");

        Assert.NotNull(result);
        Assert.Equal("A", result!.Target);
        Assert.Equal("message with spaces", result.Content);
    }

    [Fact]
    public void Parse_EmptyCallsignAfterSlash_ReturnsNull()
    {
        // "/ text" → returns null (empty callsign after slash)
        var result = PrivateMessageParser.Parse("/ text");

        Assert.Null(result);
    }

    [Fact]
    public void Parse_NoSpaceNoMessageBody_ReturnsNull()
    {
        // "/callsign" → returns null (no space, no message body)
        var result = PrivateMessageParser.Parse("/callsign");

        Assert.Null(result);
    }

    [Fact]
    public void Parse_EmptyInput_ReturnsNull()
    {
        // "" → returns null (empty input)
        var result = PrivateMessageParser.Parse("");

        Assert.Null(result);
    }

    [Fact]
    public void Parse_NullInput_ReturnsNull()
    {
        var result = PrivateMessageParser.Parse(null);

        Assert.Null(result);
    }

    [Fact]
    public void Parse_RegularMessage_ReturnsNull()
    {
        // "regular message" → returns null (no slash prefix)
        var result = PrivateMessageParser.Parse("regular message");

        Assert.Null(result);
    }

    [Fact]
    public void Parse_CallsignWithSpaceButNoContent_ReturnsEmptyContent()
    {
        // "/W1ABC " → content is empty string (space but no content after it)
        var result = PrivateMessageParser.Parse("/W1ABC ");

        Assert.NotNull(result);
        Assert.Equal("W1ABC", result!.Target);
        Assert.Equal("", result.Content);
    }

    [Fact]
    public void Parse_SlashOnly_ReturnsNull()
    {
        // "/" → returns null (nothing after slash)
        var result = PrivateMessageParser.Parse("/");

        Assert.Null(result);
    }

    [Fact]
    public void Parse_ContentWithMultipleSpaces_PreservesAllContent()
    {
        var result = PrivateMessageParser.Parse("/K2XYZ Hey there, how are you?");

        Assert.NotNull(result);
        Assert.Equal("K2XYZ", result!.Target);
        Assert.Equal("Hey there, how are you?", result.Content);
    }

    #endregion

    #region ExtractN3FjpField Tests

    [Fact]
    public void ExtractN3FjpField_ValidResponse_ExtractsOperator()
    {
        var response = "<OPERATOR:W1ABC> <BAND:20M>";

        var result = FieldExtractor.ExtractN3FjpField(response, "OPERATOR");

        Assert.Equal("W1ABC", result);
    }

    [Fact]
    public void ExtractN3FjpField_ValidResponse_ExtractsBand()
    {
        var response = "<OPERATOR:W1ABC> <BAND:20M>";

        var result = FieldExtractor.ExtractN3FjpField(response, "BAND");

        Assert.Equal("20M", result);
    }

    [Fact]
    public void ExtractN3FjpField_CaseInsensitive_ExtractsCorrectly()
    {
        var response = "<operator:W1ABC> <band:20M>";

        var result = FieldExtractor.ExtractN3FjpField(response, "OPERATOR");

        Assert.Equal("W1ABC", result);
    }

    [Fact]
    public void ExtractN3FjpField_FieldNotPresent_ReturnsEmpty()
    {
        var response = "<OPERATOR:W1ABC> <BAND:20M>";

        var result = FieldExtractor.ExtractN3FjpField(response, "MODE");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractN3FjpField_EmptyResponse_ReturnsEmpty()
    {
        var result = FieldExtractor.ExtractN3FjpField("", "OPERATOR");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractN3FjpField_EmptyFieldValue_ReturnsEmpty()
    {
        var response = "<OPERATOR:> <BAND:20M>";

        var result = FieldExtractor.ExtractN3FjpField(response, "OPERATOR");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractN3FjpField_NoClosingBracket_ReturnsEmpty()
    {
        var response = "<OPERATOR:W1ABC";

        var result = FieldExtractor.ExtractN3FjpField(response, "OPERATOR");

        Assert.Equal(string.Empty, result);
    }

    #endregion

    #region ExtractXmlElement Tests

    [Fact]
    public void ExtractXmlElement_ValidXml_ExtractsStationName()
    {
        var xml = "<RadioInfo><StationName>W1ABC</StationName><Band>20M</Band></RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "StationName");

        Assert.Equal("W1ABC", result);
    }

    [Fact]
    public void ExtractXmlElement_ValidXml_ExtractsBand()
    {
        var xml = "<RadioInfo><StationName>W1ABC</StationName><Band>20M</Band></RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "Band");

        Assert.Equal("20M", result);
    }

    [Fact]
    public void ExtractXmlElement_CaseInsensitive_ExtractsCorrectly()
    {
        var xml = "<RadioInfo><stationname>K2XYZ</stationname></RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "StationName");

        Assert.Equal("K2XYZ", result);
    }

    [Fact]
    public void ExtractXmlElement_ElementNotPresent_ReturnsEmpty()
    {
        var xml = "<RadioInfo><StationName>W1ABC</StationName></RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "Band");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractXmlElement_EmptyXml_ReturnsEmpty()
    {
        var result = FieldExtractor.ExtractXmlElement("", "StationName");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractXmlElement_EmptyElementValue_ReturnsEmpty()
    {
        var xml = "<RadioInfo><StationName></StationName></RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "StationName");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractXmlElement_NoClosingTag_ReturnsEmpty()
    {
        var xml = "<RadioInfo><StationName>W1ABC</RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "StationName");

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void ExtractXmlElement_OpCallField_ExtractsCorrectly()
    {
        var xml = "<RadioInfo><OpCall>N3FJP</OpCall><Band>40M</Band></RadioInfo>";

        var result = FieldExtractor.ExtractXmlElement(xml, "OpCall");

        Assert.Equal("N3FJP", result);
    }

    #endregion
}
