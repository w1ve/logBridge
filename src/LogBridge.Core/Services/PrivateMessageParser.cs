namespace LogBridge.Core.Services;

/// <summary>
/// Parses private message prefix syntax: /CALLSIGN message
/// Returns the target callsign and message content, or null if the input
/// is not a valid private message.
/// </summary>
public static class PrivateMessageParser
{
    /// <summary>
    /// Result of parsing a private message prefix.
    /// </summary>
    /// <param name="Target">The target callsign extracted from the prefix.</param>
    /// <param name="Content">The message body after the callsign and space.</param>
    public sealed record ParsedPrivateMessage(string Target, string Content);

    /// <summary>
    /// Attempts to parse a message string as a private message.
    /// Format: /CALLSIGN message_body
    /// 
    /// Returns null if:
    /// - Input is null or empty
    /// - Input does not start with '/'
    /// - No callsign after the slash (empty between slash and space)
    /// - No space found after the callsign (no message body separator)
    /// </summary>
    /// <param name="input">The raw message input string.</param>
    /// <returns>A <see cref="ParsedPrivateMessage"/> if valid, or null otherwise.</returns>
    public static ParsedPrivateMessage? Parse(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return null;

        if (!input.StartsWith('/'))
            return null;

        // Must have at least one character after the slash
        if (input.Length < 2)
            return null;

        // Find the space that separates callsign from message body
        var spaceIdx = input.IndexOf(' ', 1);

        // No space found means no message body separator
        if (spaceIdx < 0)
            return null;

        // Extract callsign (between '/' and the space)
        var target = input[1..spaceIdx];

        // Callsign must be non-empty (handles "/ text" case)
        if (string.IsNullOrEmpty(target))
            return null;

        // Content is everything after the space
        var content = input[(spaceIdx + 1)..];

        return new ParsedPrivateMessage(target, content);
    }
}
