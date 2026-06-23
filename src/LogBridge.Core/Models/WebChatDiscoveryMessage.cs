using System.Text.Json.Serialization;

namespace LogBridge.Core.Models;

/// <summary>
/// JSON payload broadcast via UDP for web chat URL discovery.
/// </summary>
public record WebChatDiscoveryMessage
{
    /// <summary>Service identifier — always "LogBridge-WebChat".</summary>
    [JsonPropertyName("service")]
    public string Service { get; init; } = "LogBridge-WebChat";

    /// <summary>The full web chat URL including protocol, IP, and port.</summary>
    [JsonPropertyName("url")]
    public string Url { get; init; } = string.Empty;

    /// <summary>The WebServer port number.</summary>
    [JsonPropertyName("port")]
    public int Port { get; init; }

    /// <summary>UTC timestamp of the broadcast.</summary>
    [JsonPropertyName("timestamp")]
    public string Timestamp { get; init; } = string.Empty;

    /// <summary>
    /// Validates that a discovery message meets the required contract.
    /// Checks: Service == "LogBridge-WebChat", Url is non-empty and starts with "http://", Port in 1024–65535.
    /// </summary>
    public static bool IsValid(WebChatDiscoveryMessage msg)
    {
        if (msg is null)
            return false;

        if (msg.Service != "LogBridge-WebChat")
            return false;

        if (string.IsNullOrEmpty(msg.Url) || !msg.Url.StartsWith("http://"))
            return false;

        if (msg.Port < 1024 || msg.Port > 65535)
            return false;

        return true;
    }
}
