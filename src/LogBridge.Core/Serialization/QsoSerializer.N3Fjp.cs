using System.Globalization;
using System.Text.RegularExpressions;
using LogBridge.Core.Enums;
using LogBridge.Core.Models;

namespace LogBridge.Core.Serialization;

/// <summary>
/// N3FJP API command parsing and serialization.
/// 
/// Inbound format (notifications from N3FJP Hub):
///   &lt;N3FJPEvent:QSOADDED&gt; &lt;CALL:W1ABC&gt; &lt;BAND:20M&gt; &lt;MODE:SSB&gt; ...
///   
/// Outbound format (commands to N3FJP Hub):
///   &lt;command:ADDQSO&gt; &lt;xcall:W1ABC&gt; &lt;xband:20M&gt; &lt;xmode:SSB&gt; ...
/// </summary>
public partial class QsoSerializer
{
    // Regex to extract <field:value> pairs from N3FJP commands
    private static readonly Regex FieldPattern = new(
        @"<([^:>]+):([^>]*)>",
        RegexOptions.Compiled);

    // Date format used by N3FJP: MM/dd/yyyy
    private const string N3FjpDateFormat = "MM/dd/yyyy";

    // Time format used by N3FJP: HHmm
    private const string N3FjpTimeFormat = "HHmm";

    // Inbound field mappings (N3FJP notification field names → QsoRecord properties)
    // These are case-insensitive when parsing
    private static readonly HashSet<string> InboundMappedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "N3FJPEvent", "command", "CALL", "BAND", "MODE", "DATE", "TIME", "OPERATOR", "CLASS", "SECT"
    };

    // Outbound field prefixes (QsoRecord → N3FJP command field names)
    private static readonly HashSet<string> OutboundMappedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "command", "xcall", "xband", "xmode", "xdate", "xtime", "xoperator", "xclass", "xsect"
    };

    /// <summary>
    /// Parses an N3FJP API message into a QsoRecord.
    /// Handles the real N3FJP XML format: <CMD><ENTEREVENT><CALL>W1AW</CALL><BAND>10</BAND>...</CMD>
    /// Also handles legacy <field:value> format for backwards compatibility.
    /// Returns failure for non-QSO messages (which is normal — they're just ignored).
    /// </summary>
    public ParseResult<QsoRecord> ParseN3FjpCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return ParseResult<QsoRecord>.Failure("Command string is null or empty.");
        }

        // Check if this is a <CMD>...</CMD> format message (real N3FJP API)
        if (command.TrimStart().StartsWith("<CMD>", StringComparison.OrdinalIgnoreCase))
        {
            return ParseN3FjpXmlCommand(command);
        }

        // Legacy format: <field:value> pairs
        var matches = FieldPattern.Matches(command);
        if (matches.Count == 0)
        {
            return ParseResult<QsoRecord>.Failure(
                $"No valid <field:value> pairs found in command. Raw input: {Truncate(command, 4096)}");
        }

        // Extract all field:value pairs
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in matches)
        {
            var fieldName = match.Groups[1].Value;
            var fieldValue = match.Groups[2].Value;
            fields[fieldName] = fieldValue;
        }

        var record = new QsoRecord { Source = QsoSource.N3Fjp };
        var errors = new List<string>();

        // Determine if this is an inbound event or outbound command format
        bool isInboundEvent = fields.ContainsKey("N3FJPEvent");
        bool isCommandFormat = fields.ContainsKey("command");

        if (isInboundEvent)
        {
            // Inbound notification: <N3FJPEvent:QSOADDED> <CALL:W1ABC> ...
            MapInboundFields(fields, record, errors);
        }
        else if (isCommandFormat)
        {
            // Command format: <command:ADDQSO> <xcall:W1ABC> ...
            var commandType = fields["command"].ToUpperInvariant();
            if (commandType == "ADDQSO" || commandType == "UPDATE" || commandType == "DELETE")
            {
                MapCommandFields(fields, record, errors);
            }
            else
            {
                // Unknown command type — still try to parse fields
                MapCommandFields(fields, record, errors);
            }
        }
        else
        {
            // No recognized prefix — attempt inbound-style field mapping
            MapInboundFields(fields, record, errors);
        }

        // Validate required fields
        var validationErrors = ValidateRequiredFields(record);
        if (validationErrors.Count > 0)
        {
            errors.AddRange(validationErrors);
            return ParseResult<QsoRecord>.Failure(errors);
        }

        if (errors.Count > 0)
        {
            return ParseResult<QsoRecord>.Failure(errors);
        }

        return ParseResult<QsoRecord>.Success(record);
    }

    /// <summary>
    /// Serializes a QsoRecord to N3FJP API command sequence.
    /// Outputs the CMD XML format required by the N3FJP TCP API for wire transmission.
    /// For AddQso/Update: sets call, exchange, band/mode, then enters the contact.
    /// For round-trip testing, use SerializeToN3FjpFieldFormat instead.
    /// </summary>
    public string SerializeToN3FjpCommand(QsoRecord record, N3FjpCommandType type)
    {
        return type switch
        {
            N3FjpCommandType.AddQso => SerializeAddQsoCmdXml(record),
            N3FjpCommandType.Update => SerializeAddQsoCmdXml(record),
            N3FjpCommandType.Delete => string.Empty, // N3FJP doesn't support direct deletion via API
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }

    /// <summary>
    /// Serializes a QsoRecord into the legacy <field:value> command format.
    /// Format: <command:TYPE> <xcall:CALL> <xband:BAND> <xmode:MODE> <xdate:DATE> <xtime:TIME> ...
    /// This format can be round-tripped through ParseN3FjpCommand.
    /// </summary>
    public string SerializeToN3FjpFieldFormat(QsoRecord record, N3FjpCommandType type)
    {
        var commandType = type switch
        {
            N3FjpCommandType.AddQso => "ADDQSO",
            N3FjpCommandType.Update => "UPDATE",
            N3FjpCommandType.Delete => "DELETE",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        return SerializeToFieldValueFormat(record, commandType);
    }

    /// <summary>
    /// Builds the N3FJP CMD XML command sequence to add/update a QSO.
    /// Uses the traditional approach: set fields then ENTER.
    /// Returns commands separated by newlines for sequential sending.
    /// </summary>
    private string SerializeAddQsoCmdXml(QsoRecord record)
    {
        var commands = new List<string>();

        // 1. Ignore rig polls
        commands.Add("<CMD><IGNORERIGPOLLS><VALUE>TRUE</VALUE></CMD>");

        // 2. Change band and mode
        commands.Add($"<CMD><CHANGEBM><BAND>{record.Band}</BAND><MODE>{record.Mode}</MODE></CMD>");

        // 3. Set call and fire CALLTAB
        commands.Add($"<CMD><UPDATE><CONTROL>TXTENTRYCALL</CONTROL><VALUE>{record.Callsign}</VALUE></CMD>");
        commands.Add("<CMD><ACTION><VALUE>CALLTAB</VALUE></CMD>");

        // 4. Set exchange using CONTESTEX (Field Day format: "CALL CLASS SECTION")
        var classValue = string.Empty;
        var sectionValue = string.Empty;

        record.ExchangeFields.TryGetValue("class", out classValue);
        record.ExchangeFields.TryGetValue("section", out sectionValue);

        if (string.IsNullOrEmpty(classValue) && !string.IsNullOrEmpty(record.Exchange))
            classValue = record.Exchange;
        if (string.IsNullOrEmpty(sectionValue) && record.SupplementalFields.TryGetValue("section", out var suppSection))
            sectionValue = suppSection;

        if (!string.IsNullOrEmpty(classValue) && !string.IsNullOrEmpty(sectionValue))
        {
            commands.Add($"<CMD><CONTESTEX><VALUE>{record.Callsign} {classValue} {sectionValue}</VALUE></CMD>");
        }
        else if (!string.IsNullOrEmpty(classValue))
        {
            commands.Add($"<CMD><UPDATE><CONTROL>TXTENTRYCLASS</CONTROL><VALUE>{classValue}</VALUE></CMD>");
        }

        // 5. Enter the contact
        commands.Add("<CMD><ACTION><VALUE>ENTER</VALUE></CMD>");

        // 6. Re-enable rig polls
        commands.Add("<CMD><IGNORERIGPOLLS><VALUE>FALSE</VALUE></CMD>");

        return string.Join("\n", commands);
    }

    /// <summary>
    /// Serializes a QsoRecord into the <field:value> format (internal helper).
    /// </summary>
    private string SerializeToFieldValueFormat(QsoRecord record, string commandType)
    {
        var parts = new List<string>
        {
            $"<command:{commandType}>",
            $"<xcall:{record.Callsign}>",
            $"<xband:{record.Band}>",
            $"<xmode:{record.Mode}>"
        };

        // Format timestamp as separate date and time fields
        if (record.TimestampUtc != default)
        {
            parts.Add($"<xdate:{record.TimestampUtc.ToString(N3FjpDateFormat, CultureInfo.InvariantCulture)}>");
            parts.Add($"<xtime:{record.TimestampUtc.ToString(N3FjpTimeFormat, CultureInfo.InvariantCulture)}>");
        }

        // Exchange fields
        if (record.ExchangeFields.TryGetValue("class", out var classValue) && !string.IsNullOrEmpty(classValue))
        {
            parts.Add($"<xclass:{classValue}>");
        }

        if (record.ExchangeFields.TryGetValue("section", out var sectionValue) && !string.IsNullOrEmpty(sectionValue))
        {
            parts.Add($"<xsect:{sectionValue}>");
        }

        // Operator
        if (!string.IsNullOrEmpty(record.Operator))
        {
            parts.Add($"<xoperator:{record.Operator}>");
        }

        // Supplemental fields (preserve unmapped data)
        foreach (var kvp in record.SupplementalFields)
        {
            if (!OutboundMappedFields.Contains(kvp.Key))
            {
                parts.Add($"<{kvp.Key}:{kvp.Value}>");
            }
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// Parses N3FJP XML format messages like <CMD><ENTEREVENT><CALL>W1AW</CALL>...</CMD>
    /// Only ENTEREVENT messages produce a QsoRecord; others return failure (expected).
    /// </summary>
    private ParseResult<QsoRecord> ParseN3FjpXmlCommand(string command)
    {
        // Strip <CMD> and </CMD> wrapper
        var inner = command.Trim();
        if (inner.StartsWith("<CMD>", StringComparison.OrdinalIgnoreCase))
            inner = inner[5..];
        if (inner.EndsWith("</CMD>", StringComparison.OrdinalIgnoreCase))
            inner = inner[..^6];

        // Determine the command type (first XML tag)
        var firstTagEnd = inner.IndexOf('>');
        if (firstTagEnd < 0)
            return ParseResult<QsoRecord>.Failure("Could not determine N3FJP command type.");

        var commandTag = inner[1..firstTagEnd].ToUpperInvariant();

        // Only process ENTEREVENT (QSO logged notification)
        if (commandTag != "ENTEREVENT")
        {
            return ParseResult<QsoRecord>.Failure($"Non-QSO message type: {commandTag}");
        }

        // Parse XML fields from the ENTEREVENT
        var record = new QsoRecord { Source = QsoSource.N3Fjp };

        // Use regex to extract <TAG>value</TAG> pairs
        var xmlFieldPattern = new Regex(@"<([A-Za-z_]+)>([^<]*)</\1>", RegexOptions.IgnoreCase);
        var xmlMatches = xmlFieldPattern.Matches(inner);

        foreach (Match match in xmlMatches)
        {
            var tag = match.Groups[1].Value.ToUpperInvariant();
            var value = match.Groups[2].Value;

            switch (tag)
            {
                case "CALL":
                    record.Callsign = value;
                    break;
                case "BAND":
                    record.Band = value;
                    break;
                case "MODE":
                    record.Mode = value;
                    break;
                case "MODETEST":
                    // Contest mode (CW, PH, DIG) — use if MODE is empty
                    if (string.IsNullOrEmpty(record.Mode))
                        record.Mode = value;
                    break;
                case "QSO_DATE":
                    // Format: 20160810
                    if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd",
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var datePart))
                    {
                        record.TimestampUtc = new DateTime(datePart.Year, datePart.Month, datePart.Day,
                            record.TimestampUtc.Hour, record.TimestampUtc.Minute, 0, DateTimeKind.Utc);
                    }
                    break;
                case "TIME_ON":
                    // Format: 144300 (HHmmss)
                    if (value.Length >= 4)
                    {
                        var hourStr = value[..2];
                        var minStr = value[2..4];
                        if (int.TryParse(hourStr, out var h) && int.TryParse(minStr, out var m))
                        {
                            record.TimestampUtc = new DateTime(
                                record.TimestampUtc.Year == 1 ? DateTime.UtcNow.Year : record.TimestampUtc.Year,
                                record.TimestampUtc.Month == 1 && record.TimestampUtc.Day == 1 ? DateTime.UtcNow.Month : record.TimestampUtc.Month,
                                record.TimestampUtc.Day == 1 && record.TimestampUtc.Month == 1 ? DateTime.UtcNow.Day : record.TimestampUtc.Day,
                                h, m, 0, DateTimeKind.Utc);
                        }
                    }
                    break;
                case "COUNTRY":
                    record.SupplementalFields["country"] = value;
                    break;
                case "DXCC":
                    record.SupplementalFields["dxcc"] = value;
                    break;
                case "CONT":
                    record.SupplementalFields["continent"] = value;
                    break;
                case "QSOCOUNT":
                    // Informational, not a QSO field
                    break;
                default:
                    record.SupplementalFields[match.Groups[1].Value] = value;
                    break;
            }
        }

        // If timestamp is still default, use current UTC time
        if (record.TimestampUtc == default)
            record.TimestampUtc = DateTime.UtcNow;

        // Validate required fields
        var errors = ValidateRequiredFields(record);
        if (errors.Count > 0)
        {
            return ParseResult<QsoRecord>.Failure(errors);
        }

        return ParseResult<QsoRecord>.Success(record);
    }

    /// <summary>
    /// Maps inbound notification fields (uppercase field names like CALL, BAND, MODE).
    /// </summary>
    private void MapInboundFields(Dictionary<string, string> fields, QsoRecord record, List<string> errors)
    {
        foreach (var kvp in fields)
        {
            var key = kvp.Key;
            var value = kvp.Value;

            switch (key.ToUpperInvariant())
            {
                case "N3FJPEVENT":
                    // Event type indicator, not a QSO field
                    break;
                case "COMMAND":
                    // Command type indicator, not a QSO field
                    break;
                case "CALL":
                    record.Callsign = value;
                    break;
                case "BAND":
                    record.Band = value;
                    break;
                case "MODE":
                    record.Mode = value;
                    break;
                case "DATE":
                    // Date will be combined with TIME below
                    break;
                case "TIME":
                    // Time will be combined with DATE below
                    break;
                case "CLASS":
                    record.ExchangeFields["class"] = value;
                    break;
                case "SECT":
                    record.ExchangeFields["section"] = value;
                    break;
                case "OPERATOR":
                    record.Operator = value;
                    break;
                default:
                    // Unmapped field — preserve as supplemental data
                    record.SupplementalFields[key] = value;
                    break;
            }
        }

        // Parse date + time combination
        ParseAndSetTimestamp(fields, record, errors);
    }

    /// <summary>
    /// Maps command-format fields (prefixed with x, e.g., xcall, xband, xmode).
    /// </summary>
    private void MapCommandFields(Dictionary<string, string> fields, QsoRecord record, List<string> errors)
    {
        foreach (var kvp in fields)
        {
            var key = kvp.Key;
            var value = kvp.Value;

            switch (key.ToUpperInvariant())
            {
                case "COMMAND":
                    // Command type indicator, not a QSO field
                    break;
                case "XCALL":
                    record.Callsign = value;
                    break;
                case "XBAND":
                    record.Band = value;
                    break;
                case "XMODE":
                    record.Mode = value;
                    break;
                case "XDATE":
                    // Date will be combined with XTIME below
                    break;
                case "XTIME":
                    // Time will be combined with XDATE below
                    break;
                case "XCLASS":
                    record.ExchangeFields["class"] = value;
                    break;
                case "XSECT":
                    record.ExchangeFields["section"] = value;
                    break;
                case "XOPERATOR":
                    record.Operator = value;
                    break;
                default:
                    // Unmapped field — preserve as supplemental data
                    record.SupplementalFields[key] = value;
                    break;
            }
        }

        // Parse date + time combination (using x-prefixed keys)
        ParseAndSetTimestampFromCommand(fields, record, errors);
    }

    /// <summary>
    /// Parses DATE and TIME fields from inbound notifications into TimestampUtc.
    /// </summary>
    private void ParseAndSetTimestamp(Dictionary<string, string> fields, QsoRecord record, List<string> errors)
    {
        fields.TryGetValue("DATE", out var dateStr);
        fields.TryGetValue("TIME", out var timeStr);

        if (!string.IsNullOrEmpty(dateStr) && !string.IsNullOrEmpty(timeStr))
        {
            if (TryParseDateTime(dateStr, timeStr, out var timestamp))
            {
                record.TimestampUtc = timestamp;
            }
            else
            {
                errors.Add($"Failed to parse date/time: DATE='{dateStr}', TIME='{timeStr}'. Expected formats: {N3FjpDateFormat} and {N3FjpTimeFormat}.");
            }
        }
        else if (!string.IsNullOrEmpty(dateStr) || !string.IsNullOrEmpty(timeStr))
        {
            // One is present but not the other — partial timestamp
            if (string.IsNullOrEmpty(dateStr))
                errors.Add("TIME field present but DATE field is missing.");
            if (string.IsNullOrEmpty(timeStr))
                errors.Add("DATE field present but TIME field is missing.");
        }
    }

    /// <summary>
    /// Parses XDATE and XTIME fields from command-format messages into TimestampUtc.
    /// </summary>
    private void ParseAndSetTimestampFromCommand(Dictionary<string, string> fields, QsoRecord record, List<string> errors)
    {
        fields.TryGetValue("xdate", out var dateStr);
        fields.TryGetValue("xtime", out var timeStr);

        if (!string.IsNullOrEmpty(dateStr) && !string.IsNullOrEmpty(timeStr))
        {
            if (TryParseDateTime(dateStr, timeStr, out var timestamp))
            {
                record.TimestampUtc = timestamp;
            }
            else
            {
                errors.Add($"Failed to parse date/time: xdate='{dateStr}', xtime='{timeStr}'. Expected formats: {N3FjpDateFormat} and {N3FjpTimeFormat}.");
            }
        }
        else if (!string.IsNullOrEmpty(dateStr) || !string.IsNullOrEmpty(timeStr))
        {
            if (string.IsNullOrEmpty(dateStr))
                errors.Add("xtime field present but xdate field is missing.");
            if (string.IsNullOrEmpty(timeStr))
                errors.Add("xdate field present but xtime field is missing.");
        }
    }

    /// <summary>
    /// Attempts to parse separate date and time strings into a single UTC DateTime.
    /// </summary>
    private static bool TryParseDateTime(string dateStr, string timeStr, out DateTime result)
    {
        result = default;

        if (!DateTime.TryParseExact(dateStr, N3FjpDateFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var datePart))
        {
            return false;
        }

        if (timeStr.Length != 4 || !int.TryParse(timeStr, out var timeInt))
        {
            return false;
        }

        int hours = timeInt / 100;
        int minutes = timeInt % 100;

        if (hours < 0 || hours > 23 || minutes < 0 || minutes > 59)
        {
            return false;
        }

        result = new DateTime(datePart.Year, datePart.Month, datePart.Day, hours, minutes, 0, DateTimeKind.Utc);
        return true;
    }

    /// <summary>
    /// Validates that a QsoRecord contains all required fields.
    /// </summary>
    private static List<string> ValidateRequiredFields(QsoRecord record)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(record.Callsign))
            errors.Add("Required field 'callsign' is missing or empty.");

        if (string.IsNullOrWhiteSpace(record.Band))
            errors.Add("Required field 'band' is missing or empty.");

        if (string.IsNullOrWhiteSpace(record.Mode))
            errors.Add("Required field 'mode' is missing or empty.");

        if (record.TimestampUtc == default)
            errors.Add("Required field 'timestamp' is missing or invalid.");

        return errors;
    }

    /// <summary>
    /// Truncates a string to a maximum length for logging purposes.
    /// </summary>
    private static string Truncate(string input, int maxLength)
    {
        if (input.Length <= maxLength)
            return input;
        return input[..maxLength] + "...[truncated]";
    }
}
