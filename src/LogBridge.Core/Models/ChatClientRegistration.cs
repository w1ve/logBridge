namespace LogBridge.Core.Models;

public class ChatClientRegistration
{
    public string Callsign { get; set; } = string.Empty;
    public string Band { get; set; } = string.Empty;
    public DateTime ConnectedAtUtc { get; set; }
    public string RemoteEndpoint { get; set; } = string.Empty;
}
