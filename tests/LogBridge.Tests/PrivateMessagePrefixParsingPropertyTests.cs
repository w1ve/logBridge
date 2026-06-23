using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Test case for valid private message format: a callsign and message body.
/// </summary>
public record struct ValidPrivateMessageTestCase(string Callsign, string MessageBody);

/// <summary>
/// Test case for invalid private message format: a string that should NOT parse.
/// </summary>
public record struct InvalidPrivateMessageTestCase(string Input, string Reason);

/// <summary>
/// Custom Arbitrary generators for Private Message Prefix Parsing tests.
/// </summary>
public class PrivateMessagePrefixParsingArbitraries
{
    private static Gen<string> CallsignGen()
    {
        var charGen = Gen.Elements('A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X',
            'Y', 'Z', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return Gen.Choose(1, 12).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    private static Gen<string> MessageContentGen()
    {
        // Generate printable message content 1-50 chars (printable ASCII 32-126).
        // Ensure at least one non-space character so content is meaningful.
        var charGen = Gen.Choose(32, 126).Select(c => (char)c);
        var nonSpaceCharGen = Gen.Choose(33, 126).Select(c => (char)c);

        return Gen.Choose(1, 50).SelectMany(length =>
            nonSpaceCharGen.SelectMany(firstChar =>
                Gen.ArrayOf(charGen, length > 1 ? length - 1 : 0)
                   .Select(rest =>
                   {
                       var chars = new char[length];
                       chars[0] = firstChar;
                       if (rest.Length > 0)
                           Array.Copy(rest, 0, chars, 1, rest.Length);
                       return new string(chars);
                   })));
    }

    public static Arbitrary<ValidPrivateMessageTestCase> ArbitraryValidPrivateMessageTestCase()
    {
        var gen = CallsignGen().SelectMany(callsign =>
            MessageContentGen().Select(body =>
                new ValidPrivateMessageTestCase(callsign, body)));

        return Arb.From(gen);
    }

    public static Arbitrary<InvalidPrivateMessageTestCase> ArbitraryInvalidPrivateMessageTestCase()
    {
        // Generate various non-matching input patterns
        var noSlash = CallsignGen().SelectMany(callsign =>
            MessageContentGen().Select(body =>
                new InvalidPrivateMessageTestCase(
                    $"{callsign} {body}",
                    "no slash prefix")));

        var slashNoSpace = CallsignGen().Select(callsign =>
            new InvalidPrivateMessageTestCase(
                $"/{callsign}",
                "slash with callsign but no space"));

        var bareSlash = Gen.Constant(new InvalidPrivateMessageTestCase("/", "bare slash"));

        var slashSpaceAtPosition1 = MessageContentGen().Select(body =>
            new InvalidPrivateMessageTestCase(
                $"/ {body}",
                "slash followed immediately by space (empty callsign)"));

        var gen = Gen.OneOf(noSlash, slashNoSpace, bareSlash, slashSpaceAtPosition1);

        return Arb.From(gen);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 12: Private Message Prefix Parsing
/// Validates: Requirements 9.8
///
/// For any message string beginning with a forward slash followed by a valid callsign
/// and a space, the Chat Desktop Client parser SHALL correctly extract the target callsign
/// and the message body as separate values.
/// </summary>
[Properties(Arbitrary = new[] { typeof(PrivateMessagePrefixParsingArbitraries) })]
public class PrivateMessagePrefixParsingPropertyTests
{
    /// <summary>
    /// Property 12: Private Message Prefix Parsing
    /// Generate message strings with /CALLSIGN message format.
    /// Test: parser correctly extracts target callsign and message body as separate values.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property ValidPrivateMessageFormat_IsCorrectlyParsed(ValidPrivateMessageTestCase testCase)
    {
        var input = $"/{testCase.Callsign} {testCase.MessageBody}";
        var result = PrivateMessageParser.Parse(input);

        var parsed = result != null;
        var callsignMatch = result?.Target == testCase.Callsign;
        var contentMatch = result?.Content == testCase.MessageBody;

        return (parsed && callsignMatch && contentMatch)
            .Label($"Expected Target='{testCase.Callsign}' Content='{testCase.MessageBody}', " +
                   $"got Target='{result?.Target}' Content='{result?.Content}' " +
                   $"for input='{input}'");
    }

    /// <summary>
    /// Property 12: Non-matching strings return null.
    /// Test: strings without slash prefix, without space after callsign, etc. return null.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property NonMatchingStrings_ReturnNull(InvalidPrivateMessageTestCase testCase)
    {
        var result = PrivateMessageParser.Parse(testCase.Input);

        return (result == null)
            .Label($"Expected null for '{testCase.Input}' ({testCase.Reason}), " +
                   $"got Target='{result?.Target}' Content='{result?.Content}'");
    }

    /// <summary>
    /// Property 12: Edge case - empty string returns null.
    /// </summary>
    [Fact]
    public void EmptyInput_ReturnsNull()
    {
        var result = PrivateMessageParser.Parse("");
        Assert.Null(result);
    }

    /// <summary>
    /// Property 12: Edge case - null input returns null.
    /// </summary>
    [Fact]
    public void NullInput_ReturnsNull()
    {
        var result = PrivateMessageParser.Parse(null);
        Assert.Null(result);
    }
}
