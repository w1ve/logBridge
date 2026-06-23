using LogBridge.Core.Enums;

namespace LogBridge.Core.Models;

public class QsoRecord
{
    public string Callsign { get; set; } = string.Empty;
    public string Band { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
    public string Exchange { get; set; } = string.Empty;
    public string Operator { get; set; } = string.Empty;

    /// <summary>
    /// Contest-specific exchange fields (e.g., class, section for Field Day).
    /// </summary>
    public Dictionary<string, string> ExchangeFields { get; set; } = new();

    /// <summary>
    /// Supplemental fields not mapped to core properties, preserved for round-trip fidelity.
    /// </summary>
    public Dictionary<string, string> SupplementalFields { get; set; } = new();

    /// <summary>
    /// Origin tracking for echo-loop prevention. Non-null indicates the QSO was forwarded by the Bridge.
    /// </summary>
    public string? BridgeOriginId { get; set; }

    /// <summary>
    /// Identifies which system originally produced this QSO.
    /// </summary>
    public QsoSource Source { get; set; }

    /// <summary>
    /// A QSO is valid when it has non-empty callsign, band, mode, and a non-default timestamp.
    /// </summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(Callsign)
                        && !string.IsNullOrWhiteSpace(Band)
                        && !string.IsNullOrWhiteSpace(Mode)
                        && TimestampUtc != default;
}
