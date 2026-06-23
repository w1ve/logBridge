using System.Net;
using LogBridge.Core.Enums;

namespace LogBridge.Core.Events;

/// <summary>
/// Event args raised when a valid N1MM+ UDP datagram is received and identified.
/// </summary>
public class DatagramReceivedEventArgs : EventArgs
{
    /// <summary>
    /// The raw XML content of the datagram.
    /// </summary>
    public string RawXml { get; }

    /// <summary>
    /// The identified N1MM+ message type.
    /// </summary>
    public N1MmMessageType MessageType { get; }

    /// <summary>
    /// The remote endpoint that sent the datagram.
    /// </summary>
    public IPEndPoint RemoteEndPoint { get; }

    public DatagramReceivedEventArgs(string rawXml, N1MmMessageType messageType, IPEndPoint remoteEndPoint)
    {
        RawXml = rawXml;
        MessageType = messageType;
        RemoteEndPoint = remoteEndPoint;
    }
}
