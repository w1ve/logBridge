namespace LogBridge.Core.Models;

public class ContestConfiguration
{
    public string ContestName { get; set; } = "ARRL Field Day";
    public List<string> ExchangeFields { get; set; } = new() { "class", "section" };
    public List<string> DuplicateKeyFields { get; set; } = new() { "callsign", "band", "mode" };
    public Dictionary<string, BandDefinition> Bands { get; set; } = new();
    public List<string> Modes { get; set; } = new() { "SSB", "CW", "DIG" };
}
