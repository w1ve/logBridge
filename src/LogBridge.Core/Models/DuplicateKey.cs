namespace LogBridge.Core.Models;

/// <summary>
/// Composite key used for duplicate QSO detection.
/// Callsign is stored uppercase for case-insensitive comparison.
/// Mode is normalized so equivalent modes (PH/SSB/USB/LSB, DIG/RTTY/FT8/FT4) match.
/// </summary>
public readonly record struct DuplicateKey
{
    public string Callsign { get; }
    public string Band { get; }
    public string Mode { get; }

    public DuplicateKey(string callsign, string band, string mode)
    {
        Callsign = callsign?.ToUpperInvariant() ?? string.Empty;
        Band = NormalizeBand(band ?? string.Empty);
        Mode = NormalizeMode(mode ?? string.Empty);
    }

    /// <summary>
    /// Normalizes mode so that equivalent representations match:
    /// PH, SSB, USB, LSB → "PH"
    /// CW → "CW"
    /// DIG, RTTY, FT8, FT4, PSK31, DATA → "DIG"
    /// FM → "FM"
    /// </summary>
    private static string NormalizeMode(string mode)
    {
        return mode.ToUpperInvariant() switch
        {
            "PH" or "SSB" or "USB" or "LSB" or "AM" => "PH",
            "CW" => "CW",
            "DIG" or "RTTY" or "FT8" or "FT4" or "PSK31" or "PSK" or "DATA" or "MFSK" or "JT65" or "JT9" => "DIG",
            "FM" => "FM",
            _ => mode.ToUpperInvariant()
        };
    }

    /// <summary>
    /// Normalizes band so that MHz and meter representations match:
    /// "14" and "20M" both become "14"
    /// </summary>
    private static string NormalizeBand(string band)
    {
        // If already a plain number, use as-is
        if (int.TryParse(band, out _))
            return band;

        // Strip M suffix and convert meters to MHz
        var cleaned = band.TrimEnd('M', 'm');
        if (int.TryParse(cleaned, out var meters))
        {
            return meters switch
            {
                160 => "1.8",
                80 => "3.5",
                60 => "5",
                40 => "7",
                30 => "10",
                20 => "14",
                17 => "18",
                15 => "21",
                12 => "24",
                10 => "28",
                6 => "50",
                2 => "144",
                _ => band
            };
        }

        return band;
    }
}
