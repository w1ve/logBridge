namespace LogBridge.Core.Models;

public class ChatMessage
{
    public string SenderCallsign { get; set; } = string.Empty;
    public string SenderBand { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// Target callsign for private messages. Null indicates a broadcast message.
    /// </summary>
    public string? TargetCallsign { get; set; }

    /// <summary>
    /// A message is private when it is addressed to a specific callsign.
    /// </summary>
    public bool IsPrivate => TargetCallsign != null;
}
