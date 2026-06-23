using System.Globalization;
using System.Text;
using System.Xml.Linq;
using LogBridge.Core.Enums;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using Microsoft.Extensions.Logging;
using WsjtxUtils.WsjtxMessages;

namespace LogBridge.Core.Serialization;

/// <summary>
/// Parses and serializes QSO records between N1MM+ XML and N3FJP command formats.
/// N1MM+ XML methods are in this file; N3FJP command methods are in QsoSerializer.N3Fjp.cs.
/// </summary>
public partial class QsoSerializer : IQsoSerializer
{
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";
    private const int MaxLogLength = 4096;

    private readonly ILogger<QsoSerializer>? _logger;

    // Core N1MM+ XML element names that map to QsoRecord properties
    private static readonly HashSet<string> CoreN1MmElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "call", "band", "mode", "timestamp", "exchange1", "operator"
    };

    // Maps N1MmMessageType to the expected XML root element name
    private static readonly Dictionary<N1MmMessageType, string> MessageTypeToRootElement = new()
    {
        { N1MmMessageType.ContactInfo, "contactinfo" },
        { N1MmMessageType.ContactReplace, "contactreplace" },
        { N1MmMessageType.ContactDelete, "contactdelete" },
        { N1MmMessageType.RadioInfo, "radioinfo" }
    };

    public QsoSerializer(ILogger<QsoSerializer>? logger = null)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    public ParseResult<QsoRecord> ParseN1MmXml(string xml, N1MmMessageType expectedType)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            LogN1MmParseFailure(xml ?? string.Empty, "Input XML is null or empty");
            return ParseResult<QsoRecord>.Failure("Input XML is null or empty");
        }

        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (Exception ex)
        {
            LogN1MmParseFailure(xml, $"XML parsing failed: {ex.Message}");
            return ParseResult<QsoRecord>.Failure($"XML parsing failed: {ex.Message}");
        }

        if (doc.Root == null)
        {
            LogN1MmParseFailure(xml, "XML document has no root element");
            return ParseResult<QsoRecord>.Failure("XML document has no root element");
        }

        // Validate root element matches expected message type
        var expectedRoot = MessageTypeToRootElement[expectedType];
        if (!string.Equals(doc.Root.Name.LocalName, expectedRoot, StringComparison.OrdinalIgnoreCase))
        {
            var error = $"Expected root element '{expectedRoot}' but found '{doc.Root.Name.LocalName}'";
            LogN1MmParseFailure(xml, error);
            return ParseResult<QsoRecord>.Failure(error);
        }

        var record = new QsoRecord
        {
            Source = QsoSource.N1Mm
        };

        // Parse all child elements
        foreach (var element in doc.Root.Elements())
        {
            var name = element.Name.LocalName.ToLowerInvariant();
            var value = element.Value;

            switch (name)
            {
                case "call":
                    record.Callsign = value;
                    break;
                case "band":
                    record.Band = value;
                    break;
                case "mode":
                    record.Mode = value;
                    break;
                case "timestamp":
                    if (DateTime.TryParseExact(value, TimestampFormat,
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out var ts))
                    {
                        record.TimestampUtc = ts;
                    }
                    else
                    {
                        LogN1MmParseFailure(xml, $"Invalid timestamp format: '{value}'. Expected format: {TimestampFormat}");
                        return ParseResult<QsoRecord>.Failure(
                            $"Invalid timestamp format: '{value}'. Expected format: {TimestampFormat}");
                    }
                    break;
                case "exchange1":
                    record.Exchange = value;
                    break;
                case "operator":
                    record.Operator = value;
                    break;
                default:
                    // Preserve unmapped elements in SupplementalFields using original casing
                    record.SupplementalFields[element.Name.LocalName] = value;
                    break;
            }
        }

        // Validate required fields
        var errors = ValidateRequiredFields(record);
        if (errors.Count > 0)
        {
            LogN1MmParseFailure(xml, string.Join("; ", errors));
            return ParseResult<QsoRecord>.Failure(errors);
        }

        return ParseResult<QsoRecord>.Success(record);
    }

    /// <inheritdoc/>
    public string SerializeToN1MmXml(QsoRecord record, N1MmMessageType type)
    {
        return SerializeToN1MmXml(record, type, null);
    }

    /// <summary>
    /// Serializes a QsoRecord to full N1MM+ contactinfo XML format.
    /// Uses BridgeConfiguration to fill station-specific fields (mycall, stationname, etc.).
    /// </summary>
    public string SerializeToN1MmXml(QsoRecord record, N1MmMessageType type, BridgeConfiguration? config)
    {
        var rootName = MessageTypeToRootElement[type];
        var root = new XElement(rootName);

        var myCall = config?.MyCall ?? "LogBridge";
        var stationName = config?.StationName ?? Environment.MachineName;
        var sentExchange = config?.SentExchange ?? "";

        // App identifier — use "N1MM" so N1MM+ accepts the contact
        root.Add(new XElement("app", "N1MM"));

        // Contest info
        root.Add(new XElement("contestname", "FD"));
        root.Add(new XElement("dbname", ""));
        root.Add(new XElement("contestnr", "1"));

        // Timestamp
        root.Add(new XElement("timestamp", record.TimestampUtc.ToString(TimestampFormat, CultureInfo.InvariantCulture)));

        // Station identification
        root.Add(new XElement("mycall", myCall));

        // Band as MHz number (N1MM uses "14" not "20M")
        var bandMhz = ConvertBandToN1MmFormat(record.Band);
        root.Add(new XElement("band", bandMhz));

        // Frequency fields (in 10 Hz units — e.g., 14200 kHz = 1420000)
        var freqTenHz = ConvertBandToFrequencyTenHz(record.Band);
        root.Add(new XElement("rxfreq", freqTenHz));
        root.Add(new XElement("txfreq", freqTenHz));

        // Operator
        root.Add(new XElement("operator", !string.IsNullOrEmpty(record.Operator) ? record.Operator : myCall));

        // Mode — N1MM uses USB/LSB/CW/RTTY/FT8 etc.
        root.Add(new XElement("mode", MapModeForN1Mm(record.Mode)));

        // Call worked
        root.Add(new XElement("call", record.Callsign));

        // Country/prefix info (defaults for domestic US contacts)
        root.Add(new XElement("countryprefix", GetSupplemental(record, "countryprefix", "K")));
        root.Add(new XElement("wpxprefix", ExtractWpxPrefix(record.Callsign)));
        root.Add(new XElement("stationprefix", myCall));
        root.Add(new XElement("continent", GetSupplemental(record, "continent", "NA")));

        // RST sent/received
        root.Add(new XElement("snt", "59"));
        root.Add(new XElement("sntnr", "0"));
        root.Add(new XElement("rcv", "59"));
        root.Add(new XElement("rcvnr", "0"));

        // Grid square
        root.Add(new XElement("gridsquare", ""));

        // Exchange fields — Field Day specific
        var classValue = "";
        var sectionValue = "";
        record.ExchangeFields.TryGetValue("class", out classValue!);
        record.ExchangeFields.TryGetValue("section", out sectionValue!);
        classValue ??= "";
        sectionValue ??= "";

        if (string.IsNullOrEmpty(classValue) && !string.IsNullOrEmpty(record.Exchange))
            classValue = record.Exchange;

        root.Add(new XElement("exchange1", classValue));
        root.Add(new XElement("section", sectionValue));

        // Additional fields
        root.Add(new XElement("comment", ""));
        root.Add(new XElement("qth", ""));
        root.Add(new XElement("name", ""));
        root.Add(new XElement("power", ""));
        root.Add(new XElement("misctext", ""));
        root.Add(new XElement("zone", GetSupplemental(record, "zone", "5")));
        root.Add(new XElement("prec", ""));
        root.Add(new XElement("ck", "0"));

        // Multiplier flags
        root.Add(new XElement("ismultiplier1", "0"));
        root.Add(new XElement("ismultiplier2", "0"));
        root.Add(new XElement("ismultiplier3", "0"));

        // Scoring
        root.Add(new XElement("points", "1"));
        root.Add(new XElement("radionr", "1"));
        root.Add(new XElement("run1run2", "1"));

        // Rover/station info
        root.Add(new XElement("RoverLocation", ""));
        root.Add(new XElement("RadioInterfaced", "0"));
        root.Add(new XElement("NetworkedCompNr", "0"));

        // Critical: N1MM+ requires IsOriginal=True to accept the contact
        root.Add(new XElement("IsOriginal", "True"));

        // Machine/station identification
        root.Add(new XElement("NetBiosName", stationName));
        root.Add(new XElement("IsRunQSO", "0"));
        root.Add(new XElement("StationName", stationName));

        // Unique ID for the contact
        root.Add(new XElement("ID", Guid.NewGuid().ToString("N")));
        root.Add(new XElement("IsClaimedQso", "1"));

        // Old call/timestamp (used for replace operations)
        root.Add(new XElement("oldtimestamp", record.TimestampUtc.ToString(TimestampFormat, CultureInfo.InvariantCulture)));
        root.Add(new XElement("oldcall", record.Callsign));

        // Sent exchange
        root.Add(new XElement("SentExchange", sentExchange));

        // N1MM+ expects the full XML with declaration
        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            root);

        using var sw = new System.IO.StringWriter();
        doc.Save(sw);
        return sw.ToString();
    }

    /// <summary>
    /// Converts band string (e.g., "20M", "20", "14") to N1MM MHz format (e.g., "14").
    /// </summary>
    private static string ConvertBandToN1MmFormat(string band)
    {
        if (string.IsNullOrEmpty(band)) return "14";

        // If already a number (MHz), return as-is
        if (int.TryParse(band, out _))
            return band;

        // Strip "M" suffix and convert from meter band to MHz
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

    /// <summary>
    /// Converts band string to approximate frequency in 10 Hz units for N1MM rxfreq/txfreq.
    /// E.g., "20M" or "14" → "1420000" (14.200 MHz phone portion).
    /// </summary>
    private static string ConvertBandToFrequencyTenHz(string band)
    {
        var mhz = ConvertBandToN1MmFormat(band);
        if (double.TryParse(mhz, NumberStyles.Any, CultureInfo.InvariantCulture, out var freqMhz))
        {
            // Use standard phone frequencies as default
            var phoneFreqMhz = freqMhz switch
            {
                1.8 => 1.840,
                3.5 => 3.900,
                7 => 7.200,
                10 => 10.130,
                14 => 14.200,
                18 => 18.130,
                21 => 21.300,
                24 => 24.950,
                28 => 28.400,
                50 => 50.130,
                144 => 144.200,
                _ => freqMhz
            };
            // Convert MHz to 10 Hz units: 14.200 MHz = 14200 kHz = 1420000 (10 Hz units)
            return ((long)(phoneFreqMhz * 100000)).ToString();
        }
        return "1420000"; // Default to 20m phone
    }

    /// <summary>
    /// Extracts WPX prefix from a callsign (e.g., "W1AW" → "W1", "KP4ES" → "KP4").
    /// </summary>
    private static string ExtractWpxPrefix(string callsign)
    {
        if (string.IsNullOrEmpty(callsign)) return "";

        // Find the last digit in the callsign — everything up to and including that digit is the prefix
        var lastDigitIdx = -1;
        for (int i = 0; i < callsign.Length; i++)
        {
            if (char.IsDigit(callsign[i]))
                lastDigitIdx = i;
        }

        if (lastDigitIdx >= 0)
            return callsign[..(lastDigitIdx + 1)];

        return callsign;
    }

    /// <summary>
    /// Maps mode strings to N1MM-compatible mode names.
    /// N1MM uses: CW, USB, LSB, RTTY, FT8, FT4, SSB, etc.
    /// </summary>
    private static string MapModeForN1Mm(string mode)
    {
        if (string.IsNullOrEmpty(mode)) return "USB";
        return mode.ToUpperInvariant() switch
        {
            "PH" or "SSB" => "USB",
            "DIG" => "RTTY",
            _ => mode.ToUpperInvariant()
        };
    }

    /// <summary>
    /// Gets a value from supplemental fields with a default fallback.
    /// </summary>
    private static string GetSupplemental(QsoRecord record, string key, string defaultValue)
    {
        if (record.SupplementalFields.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val))
            return val;
        return defaultValue;
    }

    private void LogN1MmParseFailure(string rawInput, string error)
    {
        var truncatedInput = rawInput.Length > MaxLogLength
            ? rawInput[..MaxLogLength] + "...[truncated]"
            : rawInput;

        _logger?.LogWarning(
            "N1MM+ XML parse failure: {Error}. Raw input: {RawInput}",
            error, truncatedInput);
    }

    /// <summary>
    /// Serializes a QsoRecord to WSJT-X binary protocol "QSO Logged" (type 5) message
    /// using the WsjtxUtils library for correct QDataStream serialization.
    /// Returns a base64-encoded string prefixed with "WSJTX_BINARY:" for BroadcastAsync.
    /// </summary>
    public string SerializeToN1MmAdif(QsoRecord record)
    {
        var mode = NormalizeModeForAdif(record.Mode);
        var freqHz = GetFrequencyHz(record.Band);

        // Build QsoLogged object and use its WriteMessage method
        var qsoLogged = new WsjtxUtils.WsjtxMessages.Messages.QsoLogged
        {
            Id = "WSJT-X",
            DateTimeOff = record.TimestampUtc,
            DXCall = record.Callsign ?? "",
            DXGrid = "",
            TXFrequencyInHz = freqHz,
            Mode = mode,
            ReportSent = "59",
            ReportReceived = "59",
            TXPower = "",
            Comments = "",
            Name = "",
            DateTimeOn = record.TimestampUtc,
            OperatorCall = record.Operator ?? "",
            MyCall = record.Operator ?? "WSJT-X",
            MyGrid = "",
            ExchangeSent = GetExchangeSent(record),
            ExchangeReceived = GetExchangeReceived(record)
        };

        // Manually build the binary message using MemoryStream
        using var ms = new System.IO.MemoryStream();

        // Header
        WriteBE32(ms, 0xADBCCBDA); // Magic
        WriteBE32(ms, 3);           // Schema
        WriteBE32(ms, 5);           // Type = QSO Logged

        // Fields
        WriteQString(ms, qsoLogged.Id);
        WriteQDateTime(ms, qsoLogged.DateTimeOff);
        WriteQString(ms, qsoLogged.DXCall);
        WriteQString(ms, qsoLogged.DXGrid);
        WriteBE64(ms, qsoLogged.TXFrequencyInHz);
        WriteQString(ms, qsoLogged.Mode);
        WriteQString(ms, qsoLogged.ReportSent);
        WriteQString(ms, qsoLogged.ReportReceived);
        WriteQString(ms, qsoLogged.TXPower);
        WriteQString(ms, qsoLogged.Comments);
        WriteQString(ms, qsoLogged.Name);
        WriteQDateTime(ms, qsoLogged.DateTimeOn);
        WriteQString(ms, qsoLogged.OperatorCall);
        WriteQString(ms, qsoLogged.MyCall);
        WriteQString(ms, qsoLogged.MyGrid);
        WriteQString(ms, qsoLogged.ExchangeSent);
        WriteQString(ms, qsoLogged.ExchangeReceived);

        return "WSJTX_BINARY:" + Convert.ToBase64String(ms.ToArray());
    }

    // QDataStream string format: 4-byte big-endian length (in bytes) + UTF-8 bytes
    // Empty string = length 0, null string = length 0xFFFFFFFF
    private static void WriteQString(System.IO.MemoryStream ms, string? value)
    {
        if (value == null)
        {
            WriteBE32(ms, 0xFFFFFFFF);
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteBE32(ms, (uint)bytes.Length);
        ms.Write(bytes, 0, bytes.Length);
    }

    private static void WriteQDateTime(System.IO.MemoryStream ms, DateTime dt)
    {
        // QDate as Julian Day Number (qint64)
        long julianDay = (long)(dt.ToOADate() + 2415018.5);
        WriteBE64S(ms, julianDay);
        // QTime as milliseconds since midnight (quint32)
        WriteBE32(ms, (uint)dt.TimeOfDay.TotalMilliseconds);
        // Timespec byte: 1 = UTC
        ms.WriteByte(1);
    }

    private static void WriteBE32(System.IO.MemoryStream ms, uint value)
    {
        ms.WriteByte((byte)((value >> 24) & 0xFF));
        ms.WriteByte((byte)((value >> 16) & 0xFF));
        ms.WriteByte((byte)((value >> 8) & 0xFF));
        ms.WriteByte((byte)(value & 0xFF));
    }

    private static void WriteBE64(System.IO.MemoryStream ms, ulong value)
    {
        ms.WriteByte((byte)((value >> 56) & 0xFF));
        ms.WriteByte((byte)((value >> 48) & 0xFF));
        ms.WriteByte((byte)((value >> 40) & 0xFF));
        ms.WriteByte((byte)((value >> 32) & 0xFF));
        ms.WriteByte((byte)((value >> 24) & 0xFF));
        ms.WriteByte((byte)((value >> 16) & 0xFF));
        ms.WriteByte((byte)((value >> 8) & 0xFF));
        ms.WriteByte((byte)(value & 0xFF));
    }

    private static void WriteBE64S(System.IO.MemoryStream ms, long value)
    {
        WriteBE64(ms, (ulong)value);
    }

    private static string GetExchangeSent(QsoRecord record)
    {
        var parts = new List<string>();
        if (record.ExchangeFields.TryGetValue("class", out var cls) && !string.IsNullOrEmpty(cls))
            parts.Add(cls);
        if (record.ExchangeFields.TryGetValue("section", out var sect) && !string.IsNullOrEmpty(sect))
            parts.Add(sect);
        return parts.Count > 0 ? string.Join(" ", parts) : "";
    }

    private static string GetExchangeReceived(QsoRecord record)
    {
        if (!string.IsNullOrEmpty(record.Exchange))
            return record.Exchange;
        return GetExchangeSent(record);
    }

    /// <summary>
    /// Builds a WSJT-X Heartbeat message (type 0) to register with N1MM+.
    /// N1MM+ requires periodic heartbeats to recognize a WSJT-X client before accepting QSO messages.
    /// </summary>
    public static string BuildWsjtxHeartbeat()
    {
        using var ms = new System.IO.MemoryStream();

        WriteBE32(ms, 0xADBCCBDA); // Magic
        WriteBE32(ms, 3);           // Schema
        WriteBE32(ms, 0);           // Type = Heartbeat

        WriteQString(ms, "WSJT-X");  // Id
        WriteBE32(ms, 3);            // Max schema number
        WriteQString(ms, "2.6.1");   // Version
        WriteQString(ms, "");        // Revision

        return "WSJTX_BINARY:" + Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>
    /// Builds a WSJT-X Status message (type 1) to update N1MM+ with current state.
    /// </summary>
    public static string BuildWsjtxStatus(ulong dialFreqHz, string mode, string myCall)
    {
        using var ms = new System.IO.MemoryStream();

        WriteBE32(ms, 0xADBCCBDA); // Magic
        WriteBE32(ms, 3);           // Schema
        WriteBE32(ms, 1);           // Type = Status

        WriteQString(ms, "WSJT-X");      // Id
        WriteBE64(ms, dialFreqHz);        // Dial Frequency (Hz)
        WriteQString(ms, mode);           // Mode
        WriteQString(ms, "");             // DX call
        WriteQString(ms, "");             // Report
        WriteQString(ms, mode);           // Tx Mode
        ms.WriteByte(0);                  // Tx Enabled = false
        ms.WriteByte(0);                  // Transmitting = false
        ms.WriteByte(0);                  // Decoding = false
        WriteBE32(ms, 0);                 // Rx DF
        WriteBE32(ms, 0);                 // Tx DF
        WriteQString(ms, myCall);         // DE call
        WriteQString(ms, "");             // DE grid
        WriteQString(ms, "");             // DX grid
        ms.WriteByte(0);                  // Tx Watchdog = false
        WriteQString(ms, "");             // Sub-mode
        ms.WriteByte(0);                  // Fast mode = false
        ms.WriteByte(3);                  // Special Operation Mode = 3 (FIELD DAY)
        WriteBE32(ms, 0xFFFFFFFF);        // Frequency Tolerance (not applicable)
        WriteBE32(ms, 0xFFFFFFFF);        // T/R Period (not applicable)
        WriteQString(ms, "Default");      // Configuration Name

        return "WSJTX_BINARY:" + Convert.ToBase64String(ms.ToArray());
    }

    private static ulong GetFrequencyHz(string band)
    {
        if (string.IsNullOrEmpty(band)) return 14200000;

        if (int.TryParse(band, out var mhz))
        {
            return mhz switch
            {
                1 or 2 => 1850000,
                3 or 4 => 3550000,
                7 => 7150000,
                10 => 10130000,
                14 => 14200000,
                18 => 18100000,
                21 => 21200000,
                24 => 24930000,
                28 or 29 => 28400000,
                50 or 51 => 50100000,
                144 or 145 => 144200000,
                _ => (ulong)(mhz * 1000000)
            };
        }

        var cleaned = band.TrimEnd('M', 'm');
        if (int.TryParse(cleaned, out var meters))
        {
            return meters switch
            {
                160 => 1850000,
                80 => 3550000,
                40 => 7150000,
                30 => 10130000,
                20 => 14200000,
                17 => 18100000,
                15 => 21200000,
                12 => 24930000,
                10 => 28400000,
                6 => 50100000,
                2 => 144200000,
                _ => 14200000
            };
        }

        return 14200000;
    }

    private static string NormalizeModeForAdif(string mode)
    {
        if (string.IsNullOrEmpty(mode)) return "SSB";
        return mode.ToUpperInvariant() switch
        {
            "PH" or "USB" or "LSB" or "SSB" => "SSB",
            "CW" => "CW",
            "DIG" or "RTTY" => "RTTY",
            "FT8" => "FT8",
            "FT4" => "FT4",
            _ => mode.ToUpperInvariant()
        };
    }

    private static string AdifField(string name, string value)
    {
        return $"<{name}:{value.Length}>{value} ";
    }

    private static string ConvertBandToFreqMhzString(string band)
    {
        if (string.IsNullOrEmpty(band)) return "14.200";

        // If already a decimal MHz value
        if (band.Contains('.')) return band;

        // If numeric MHz
        if (int.TryParse(band, out var mhz))
        {
            return mhz switch
            {
                1 or 2 => "1.850",
                3 or 4 => "3.550",
                7 => "7.150",
                10 => "10.130",
                14 => "14.200",
                18 => "18.100",
                21 => "21.200",
                24 => "24.930",
                28 or 29 => "28.400",
                50 or 51 => "50.100",
                144 or 145 => "144.200",
                _ => $"{mhz}.000"
            };
        }

        // If meter band with M suffix (e.g., "20M")
        var cleaned = band.TrimEnd('M', 'm');
        if (int.TryParse(cleaned, out var meters))
        {
            return meters switch
            {
                160 => "1.850",
                80 => "3.550",
                40 => "7.150",
                30 => "10.130",
                20 => "14.200",
                17 => "18.100",
                15 => "21.200",
                12 => "24.930",
                10 => "28.400",
                6 => "50.100",
                2 => "144.200",
                _ => "14.200"
            };
        }

        return "14.200";
    }
}
