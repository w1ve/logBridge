namespace LogBridge.Core.Models;

public class BandDefinition
{
    public string Name { get; set; } = string.Empty;
    public double LowerFreqMhz { get; set; }
    public double UpperFreqMhz { get; set; }
}
