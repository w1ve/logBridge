using System.Net;
using System.Net.Sockets;
using System.Text;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;
using LogBridge.Core.Services;

namespace LogBridge.IntegrationTests;

/// <summary>
/// End-to-end integration test: N1MM+ → N3FJP routing.
/// Sends a ContactInfo UDP datagram (simulating N1MM+) to the real N1MmUdpAdapter,
/// which raises DatagramReceived. The event handler parses and routes via QsoRouter,
/// which sends an ADDQSO command to the real N3FjpTcpAdapter connected to a mock
/// TCP server (simulating N3FJP Hub). The mock server reads and verifies the command.
/// </summary>
public class N1MmToN3FjpRoutingTests : IAsyncLifetime
{
    private TcpListener _mockN3FjpHub = null!;
    private TcpClient? _hubClientConnection;
    private NetworkStream? _hubStream;

    private N3FjpTcpAdapter _n3FjpAdapter = null!;
    private N1MmUdpAdapter _n1MmAdapter = null!;
    private QsoRouter _router = null!;
    private QsoSerializer _serializer = null!;
    private DuplicateIndex _duplicateIndex = null!;

    private int _mockHubPort;
    private int _udpListenPort;
    private CancellationTokenSource _cts = null!;

    public async Task InitializeAsync()
    {
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        _serializer = new QsoSerializer();
        _duplicateIndex = new DuplicateIndex();

        // Start mock N3FJP Hub TCP server on a random port
        _mockN3FjpHub = new TcpListener(IPAddress.Loopback, 0);
        _mockN3FjpHub.Start();
        _mockHubPort = ((IPEndPoint)_mockN3FjpHub.LocalEndpoint).Port;

        // Accept connections in the background
        var acceptTask = _mockN3FjpHub.AcceptTcpClientAsync(_cts.Token);

        // Create and connect N3FjpTcpAdapter to mock hub
        _n3FjpAdapter = new N3FjpTcpAdapter(_serializer);
        await _n3FjpAdapter.ConnectAsync("127.0.0.1", _mockHubPort, _cts.Token);

        // Get the accepted connection on the mock hub side
        _hubClientConnection = await acceptTask;
        _hubStream = _hubClientConnection.GetStream();

        // Create N1MmUdpAdapter on a random port
        _udpListenPort = GetRandomPort();
        var config = new BridgeConfiguration
        {
            N1MmBroadcastPort = _udpListenPort,
            N1MmBroadcastDestinations = new List<string> { "127.0.0.1" }
        };
        _n1MmAdapter = new N1MmUdpAdapter(_serializer, config);
        await _n1MmAdapter.StartListeningAsync(_udpListenPort, _cts.Token);

        // Create and start QsoRouter
        _router = new QsoRouter(_n3FjpAdapter, _n1MmAdapter, _duplicateIndex, _serializer, config);
        await _router.StartAsync(_cts.Token);

        // Wire N1MmAdapter.DatagramReceived → parse → route via QsoRouter
        _n1MmAdapter.DatagramReceived += OnDatagramReceived;
    }

    public async Task DisposeAsync()
    {
        _n1MmAdapter.DatagramReceived -= OnDatagramReceived;

        await _router.StopAsync();
        await _n1MmAdapter.StopAsync();
        await _n3FjpAdapter.DisconnectAsync();

        _hubStream?.Dispose();
        _hubClientConnection?.Dispose();
        _mockN3FjpHub.Stop();

        _n1MmAdapter.Dispose();
        _n3FjpAdapter.Dispose();
        _cts.Dispose();
    }

    [Fact]
    public async Task ContactInfo_UDP_Datagram_Is_Routed_To_N3FJP_As_AddQso_Command()
    {
        // Arrange: ContactInfo XML datagram simulating N1MM+ broadcast
        var contactInfoXml = "<contactinfo>" +
                             "<call>K2XYZ</call>" +
                             "<band>40M</band>" +
                             "<mode>CW</mode>" +
                             "<timestamp>2024-06-22 19:00:00</timestamp>" +
                             "</contactinfo>";

        // Act: Send the UDP datagram to the adapter's listening port (simulating N1MM+)
        using var udpSender = new UdpClient();
        var data = Encoding.UTF8.GetBytes(contactInfoXml);
        var endpoint = new IPEndPoint(IPAddress.Loopback, _udpListenPort);
        await udpSender.SendAsync(data, data.Length, endpoint);

        // Assert: Read the commands that were sent by N3FjpTcpAdapter to the mock Hub
        // The router sends a multi-line CMD XML sequence; first line is IGNORERIGPOLLS
        var receivedCommand = await ReadLineFromHubAsync(_cts.Token);
        Assert.Contains("<CMD><IGNORERIGPOLLS><VALUE>TRUE</VALUE></CMD>", receivedCommand);

        // Read remaining lines to find the call entry
        var allCommands = new StringBuilder(receivedCommand);
        for (int i = 0; i < 6; i++) // Expect up to 7 lines total
        {
            try
            {
                var line = await ReadLineFromHubAsync(_cts.Token);
                allCommands.AppendLine(line);
            }
            catch { break; }
        }

        var fullOutput = allCommands.ToString();
        Assert.Contains("K2XYZ", fullOutput);
        Assert.Contains("40M", fullOutput);
        Assert.Contains("CW", fullOutput);
    }

    /// <summary>
    /// Handles DatagramReceived from N1MmUdpAdapter: parses the XML and routes via QsoRouter.
    /// This simulates the wiring done in the Bridge main form.
    /// </summary>
    private async void OnDatagramReceived(object? sender, DatagramReceivedEventArgs e)
    {
        if (e.MessageType != N1MmMessageType.ContactInfo)
            return;

        var parseResult = _serializer.ParseN1MmXml(e.RawXml, N1MmMessageType.ContactInfo);
        if (!parseResult.IsSuccess || parseResult.Value == null)
            return;

        await _router.HandleN1MmQsoAsync(parseResult.Value);
    }

    /// <summary>
    /// Reads a newline-delimited line from the mock N3FJP Hub's accepted connection.
    /// </summary>
    private async Task<string> ReadLineFromHubAsync(CancellationToken ct)
    {
        var buffer = new byte[4096];
        var sb = new StringBuilder();

        while (!ct.IsCancellationRequested)
        {
            var bytesRead = await _hubStream!.ReadAsync(buffer, ct);
            if (bytesRead == 0)
                throw new InvalidOperationException("Mock Hub connection closed unexpectedly.");

            var chunk = Encoding.UTF8.GetString(buffer, 0, bytesRead);
            sb.Append(chunk);

            var content = sb.ToString();
            var newlineIndex = content.IndexOf('\n');
            if (newlineIndex >= 0)
            {
                return content[..newlineIndex].TrimEnd('\r');
            }
        }

        throw new OperationCanceledException("Timed out waiting for command from N3FjpTcpAdapter.");
    }

    /// <summary>
    /// Gets a random available port by temporarily binding to port 0.
    /// </summary>
    private static int GetRandomPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
