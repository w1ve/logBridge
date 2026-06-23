using LogBridge.Core.Enums;

namespace LogBridge.Core.Models;

public class BridgeConfiguration
{
    public string N3FjpHost { get; set; } = "localhost";
    public int N3FjpPort { get; set; } = 1100;
    public string N1MmHost { get; set; } = "localhost";
    public int N1MmBroadcastPort { get; set; } = 12060;
    public int ChatServerPort { get; set; } = 7300;
    public int WebServerPort { get; set; } = 8080;
    public int ReconnectIntervalSeconds { get; set; } = 5;
    public string ContestConfigFile { get; set; } = "contest.json";
    public List<string> N1MmBroadcastDestinations { get; set; } = new() { "127.0.0.1" };

    /// <summary>
    /// UDP port that N1MM+ listens on for inbound QSO logging from external programs.
    /// Default: 2333. N1MM+ expects ADIF format: &lt;command:3&gt;Log &lt;parameters:nnn&gt;ADIF...
    /// </summary>
    public int N1MmInboundPort { get; set; } = 2333;
    public LogLevel DisplayLogLevel { get; set; } = LogLevel.Informational;

    /// <summary>
    /// UDP port used to broadcast the web chat URL for auto-discovery.
    /// Default: 7310. Valid range: 1024–65535.
    /// </summary>
    public int WebChatDiscoveryPort { get; set; } = 7310;

    /// <summary>
    /// The station callsign used in N1MM+ contactinfo messages (mycall, stationprefix fields).
    /// This should match the callsign configured in N1MM+.
    /// </summary>
    public string MyCall { get; set; } = "KP4ES";

    /// <summary>
    /// The station name / NetBIOS name for N1MM+ contactinfo messages.
    /// Used in StationName and NetBiosName fields.
    /// Defaults to local machine name if empty.
    /// </summary>
    public string StationName { get; set; } = Environment.MachineName;

    /// <summary>
    /// The sent exchange for Field Day (e.g., "4A ME").
    /// Used in SentExchange field of N1MM+ contactinfo messages.
    /// </summary>
    public string SentExchange { get; set; } = "";
}
