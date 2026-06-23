using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using Microsoft.Extensions.Logging;

namespace LogBridge.Core.Services;

/// <summary>
/// UDP adapter for N1MM+ broadcast communication.
/// Binds a UDP listener on a configured port and parses incoming XML datagrams.
/// Broadcasts outgoing XML datagrams to configured destinations.
/// </summary>
public class N1MmUdpAdapter : IN1MmUdpAdapter
{
    private const int MaxDatagramSize = 4096;
    private const int StopTimeoutMs = 2000;

    private static readonly HashSet<string> RecognizedRootElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "contactinfo",
        "contactreplace",
        "contactdelete",
        "radioinfo"
    };

    // Non-contact message types that N1MM broadcasts — silently ignored
    private static readonly HashSet<string> IgnoredRootElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "dynamicresults",
        "spot",
        "appinfo",
        "LookupInfo",
        "scoreinfo"
    };

    private readonly ILogger<N1MmUdpAdapter>? _logger;
    private readonly IQsoSerializer _serializer;
    private readonly BridgeConfiguration _configuration;

    private UdpClient? _listener;
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private ListenerState _state = ListenerState.Inactive;
    private bool _disposed;

    /// <summary>
    /// Raised when a valid N1MM+ datagram is received and parsed.
    /// </summary>
    public event EventHandler<DatagramReceivedEventArgs>? DatagramReceived;

    /// <inheritdoc />
    public ListenerState State
    {
        get => _state;
        private set
        {
            if (_state == value) return;
            var previous = _state;
            _state = value;
            StateChanged?.Invoke(this, new ListenerStateChangedEventArgs(previous, value));
        }
    }

    /// <inheritdoc />
    public event EventHandler<ListenerStateChangedEventArgs>? StateChanged;

    public N1MmUdpAdapter(
        IQsoSerializer serializer,
        BridgeConfiguration configuration,
        ILogger<N1MmUdpAdapter>? logger = null)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartListeningAsync(int port, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (State == ListenerState.Listening)
        {
            _logger?.LogWarning("N1MM+ UDP adapter is already listening on port {Port}", port);
            return Task.CompletedTask;
        }

        try
        {
            _listener = new UdpClient(port);
        }
        catch (SocketException ex)
        {
            _logger?.LogError(ex, "Failed to bind UDP port {Port}: {Message}. Ensure LogBridge is started before N1MM+, or configure a different port.", port, ex.Message);
            State = ListenerState.Faulted;
            return Task.CompletedTask;
        }

        _listenCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        State = ListenerState.Listening;
        _logger?.LogInformation("N1MM+ UDP adapter listening on port {Port}", port);

        _listenTask = Task.Run(() => ReceiveLoopAsync(_listenCts.Token), _listenCts.Token);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        if (State != ListenerState.Listening)
        {
            return;
        }

        _listenCts?.Cancel();

        // Wait for the receive loop to exit, with a timeout of 2 seconds
        if (_listenTask != null)
        {
            var completed = await Task.WhenAny(_listenTask, Task.Delay(StopTimeoutMs));
            if (completed != _listenTask)
            {
                _logger?.LogWarning("N1MM+ UDP adapter receive loop did not exit within {Timeout}ms", StopTimeoutMs);
            }
        }

        CleanupListener();
        State = ListenerState.Inactive;
        _logger?.LogInformation("N1MM+ UDP adapter stopped");
    }

    /// <inheritdoc />
    public async Task BroadcastAsync(string xmlDatagram, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(xmlDatagram))
        {
            _logger?.LogWarning("BroadcastAsync called with null or empty datagram");
            return;
        }

        byte[] data;
        if (xmlDatagram.StartsWith("WSJTX_BINARY:"))
        {
            // Binary WSJT-X protocol message encoded as base64
            data = Convert.FromBase64String(xmlDatagram["WSJTX_BINARY:".Length..]);
        }
        else
        {
            data = Encoding.UTF8.GetBytes(xmlDatagram);
        }

        if (data.Length > MaxDatagramSize)
        {
            _logger?.LogWarning(
                "Outgoing datagram exceeds maximum size ({Size} > {MaxSize}). Truncating is not supported; discarding.",
                data.Length, MaxDatagramSize);
            return;
        }

        var port = _configuration.N1MmInboundPort; // Send TO N1MM+'s external logging port (default 2333)
        var destinations = _configuration.N1MmBroadcastDestinations ?? new List<string> { "127.0.0.1" };

        using var sender = new UdpClient();

        foreach (var dest in destinations)
        {
            try
            {
                var endpoint = new IPEndPoint(IPAddress.Parse(dest), port);
                await sender.SendAsync(data, data.Length, endpoint);

                _logger?.LogDebug(
                    "Sent datagram ({Size} bytes) to {Destination}:{Port}",
                    data.Length, dest, port);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex,
                    "Failed to send datagram to {Destination}:{Port}: {Message}",
                    dest, port, ex.Message);
            }
        }
    }

    /// <summary>
    /// Main receive loop that listens for incoming UDP datagrams.
    /// </summary>
    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var diagPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n1mm_diag.txt");
        await File.AppendAllTextAsync(diagPath, $"[{DateTime.UtcNow:O}] Receive loop started on {_listener?.Client?.LocalEndPoint}\n");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await _listener!.ReceiveAsync(ct);
                var rawData = result.Buffer;

                await File.AppendAllTextAsync(diagPath, $"[{DateTime.UtcNow:O}] UDP received from {result.RemoteEndPoint} ({rawData.Length} bytes)\n");
                _logger?.LogInformation("UDP datagram received from {RemoteEndPoint} ({Size} bytes)",
                    result.RemoteEndPoint, rawData.Length);

                if (rawData.Length > MaxDatagramSize)
                {
                    _logger?.LogWarning(
                        "Received datagram exceeds maximum size ({Size} > {MaxSize}). Discarding.",
                        rawData.Length, MaxDatagramSize);
                    continue;
                }

                var rawXml = Encoding.UTF8.GetString(rawData);
                ProcessDatagram(rawXml, result.RemoteEndPoint);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown
                break;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                // Socket closed during shutdown
                break;
            }
            catch (ObjectDisposedException)
            {
                // Listener disposed during shutdown
                break;
            }
            catch (Exception ex)
            {
                var diagPath2 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n1mm_diag.txt");
                File.AppendAllText(diagPath2, $"[{DateTime.UtcNow:O}] ERROR in receive loop: {ex.GetType().Name}: {ex.Message}\n");
                _logger?.LogError(ex, "Error receiving UDP datagram: {Message}", ex.Message);
            }
        }

        {
            var diagPath3 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n1mm_diag.txt");
            File.AppendAllText(diagPath3, $"[{DateTime.UtcNow:O}] Receive loop EXITED. Cancelled={ct.IsCancellationRequested}\n");
        }
        _logger?.LogWarning("N1MM+ receive loop exited. IsCancellationRequested={IsCancelled}",
            ct.IsCancellationRequested);
    }

    /// <summary>
    /// Processes a received UDP datagram: validates XML, identifies message type, and raises event.
    /// </summary>
    private void ProcessDatagram(string rawXml, IPEndPoint remoteEndPoint)
    {
        var diagPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n1mm_diag.txt");
        File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] ProcessDatagram called, XML length={rawXml.Length}\n");

        XDocument doc;
        try
        {
            doc = XDocument.Parse(rawXml);
        }
        catch (Exception ex)
        {
            File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] XML parse FAILED: {ex.Message}\n");
            LogMalformedDatagram(rawXml, $"XML parsing failed: {ex.Message}");
            return;
        }

        if (doc.Root == null)
        {
            File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] No root element\n");
            LogMalformedDatagram(rawXml, "XML document has no root element");
            return;
        }

        var rootName = doc.Root.Name.LocalName;
        File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] Root element: '{rootName}'\n");

        if (!RecognizedRootElements.Contains(rootName))
        {
            // Silently ignore known non-contact broadcasts (dynamicresults, spot, etc.)
            if (IgnoredRootElements.Contains(rootName))
            {
                return;
            }

            File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] UNRECOGNIZED root element: '{rootName}'\n");
            LogMalformedDatagram(rawXml, $"Unrecognized root element: '{rootName}'. Expected one of: contactinfo, contactreplace, contactdelete, radioinfo");
            return;
        }

        var messageType = rootName.ToLowerInvariant() switch
        {
            "contactinfo" => N1MmMessageType.ContactInfo,
            "contactreplace" => N1MmMessageType.ContactReplace,
            "contactdelete" => N1MmMessageType.ContactDelete,
            "radioinfo" => N1MmMessageType.RadioInfo,
            _ => throw new InvalidOperationException($"Unexpected root element: {rootName}")
        };

        _logger?.LogDebug(
            "Received {MessageType} datagram from {RemoteEndPoint} ({Size} bytes)",
            messageType, remoteEndPoint, Encoding.UTF8.GetByteCount(rawXml));

        if (messageType == N1MmMessageType.ContactInfo || messageType == N1MmMessageType.ContactReplace)
        {
            var diagPathEvt = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n1mm_diag.txt");
            File.AppendAllText(diagPathEvt, $"[{DateTime.UtcNow:O}] Firing DatagramReceived for {messageType}. Raw XML:\n{rawXml}\n---END---\n");
        }

        DatagramReceived?.Invoke(this, new DatagramReceivedEventArgs(rawXml, messageType, remoteEndPoint));
    }

    /// <summary>
    /// Logs malformed datagram content (truncated to 4096 chars) and the parse error.
    /// </summary>
    private void LogMalformedDatagram(string rawContent, string error)
    {
        var truncated = rawContent.Length > MaxDatagramSize
            ? rawContent[..MaxDatagramSize] + "...[truncated]"
            : rawContent;

        _logger?.LogWarning(
            "N1MM+ malformed datagram discarded: {Error}. Raw content: {RawContent}",
            error, truncated);
    }

    private void CleanupListener()
    {
        try
        {
            _listener?.Close();
            _listener?.Dispose();
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Exception during UDP listener cleanup");
        }
        finally
        {
            _listener = null;
            _listenCts?.Dispose();
            _listenCts = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _listenCts?.Cancel();
        CleanupListener();

        GC.SuppressFinalize(this);
    }
}
