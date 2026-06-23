namespace LogBridge.Core.Services;

/// <summary>
/// Helper methods for extracting field values from N3FJP and N1MM+ responses.
/// These are used by the Chat Desktop Client for auto-detection of operator
/// callsign and band from running logger instances.
/// </summary>
public static class FieldExtractor
{
    /// <summary>
    /// Extracts a field value from an N3FJP-style response string.
    /// N3FJP fields are in format: &lt;FIELDNAME:value&gt;
    /// </summary>
    /// <param name="response">The raw response string from N3FJP.</param>
    /// <param name="fieldName">The field name to extract (case-insensitive).</param>
    /// <returns>The field value, or empty string if not found.</returns>
    public static string ExtractN3FjpField(string response, string fieldName)
    {
        if (string.IsNullOrEmpty(response) || string.IsNullOrEmpty(fieldName))
            return string.Empty;

        var prefix = $"<{fieldName}:";
        var startIdx = response.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (startIdx < 0)
            return string.Empty;

        startIdx += prefix.Length;
        var endIdx = response.IndexOf('>', startIdx);
        if (endIdx < 0)
            return string.Empty;

        return response[startIdx..endIdx];
    }

    /// <summary>
    /// Extracts an XML element value using simple string-based parsing.
    /// Looks for &lt;element&gt;value&lt;/element&gt; pattern (case-insensitive tags).
    /// </summary>
    /// <param name="xml">The XML string to search.</param>
    /// <param name="element">The element name to extract.</param>
    /// <returns>The element text content, or empty string if not found.</returns>
    public static string ExtractXmlElement(string xml, string element)
    {
        if (string.IsNullOrEmpty(xml) || string.IsNullOrEmpty(element))
            return string.Empty;

        var openTag = $"<{element}>";
        var closeTag = $"</{element}>";
        var startIdx = xml.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
        if (startIdx < 0) return string.Empty;

        startIdx += openTag.Length;
        var endIdx = xml.IndexOf(closeTag, startIdx, StringComparison.OrdinalIgnoreCase);
        if (endIdx < 0) return string.Empty;

        return xml[startIdx..endIdx];
    }
}
