using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using LogBridge.Core.Enums;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;
using LogBridge.Core.Services;
using NSubstitute;

namespace LogBridge.IntegrationTests;

/// <summary>
/// Integration test verifying end-to-end QSO routing from N3FJP Hub to N1MM+ UDP broadcast.
/// Uses an in-process TCP server (mock N3FJP Hub) and UDP listener (mock N1MM+ instance).
/// Validates: Requirements 16.3
/// </summary>
public class N3FjpToN1MmRoutingTests : IAsyncLifetime
{
    private TcpListener _mockN3FjpHub = null!;
    private UdpClient _udpListener = null!;
    private int _tcpPort;
    private int _udpPort;

    public Task InitializeAsync()
    {
        // Find available ports for TCP and UDP
        _tcpPort = GetAvailablePort();
        _udpPort = GetAvailablePort();

        // Start mock N3FJP Hub (TCP server)
        _mockN3FjpHub = new TcpListener(IPAddress.Loopback, _tcpPort);
        _mockN3FjpHub.Start();

        // Start UDP listener to capture N1MM+ broadcasts
        _udpListener = new UdpClient(_udpPort);

        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _mockN3FjpHub.Stop();
        _udpListener.Close();
        _udpListener.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task N3FjpQsoNotification_IsRoutedToN1MmUdpBroadcast_WithCorrectXml()
    {
        // Arrange
        var expectedCallsign = "W1ABC";
        var expectedBand = "20M";
        var expectedMode = "SSB";
        var expectedDate = "06/22/2024";
        var expectedTime = "1830";

        // N3FJP notification message with angle-bracket field:value pairs
        var n3FjpMessage = $"<N3FJPEvent:QSOADDED> <CALL:{expectedCallsign}> <BAND:{expectedBand}> <MODE:{expectedMode}> <DATE:{expectedDate}> <TIME:{expectedTime}>";

        // Configure BridgeConfiguration to broadcast to our UDP listener on loopback
        var config = new BridgeConfiguration
        {
            N1MmBroadcastPort = _udpPort,
            N1MmBroadcastDestinations = new List<string> { "127.0.0.1" }
        };

        // Create real implementations
        var serializer = new QsoSerializer();
        var duplicateIndex = new DuplicateIndex();
        var n1MmAdapter = new N1MmUdpAdapter(serializer, config);

        // Use NSubstitute for IN3FjpTcpAdapter since we only need the interface for QsoRouter
        // but we're using the real adapter for the TCP connection
        var realN3FjpAdapter = new N3FjpTcpAdapter(serializer);

        var router = new QsoRouter(realN3FjpAdapter, n1MmAdapter, duplicateIndex, serializer, config);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Start the router
        await router.StartAsync(cts.Token);

        // Wire MessageReceived → parse → route
        realN3FjpAdapter.MessageReceived += async (sender, message) =>
        {
            var parseResult = serializer.ParseN3FjpCommand(message);
            if (parseResult.IsSuccess && parseResult.Value != null)
            {
                await router.HandleN3FjpQsoAsync(parseResult.Value);
            }
        };

        // Start a task to receive UDP datagram
        var udpReceiveTask = _udpListener.ReceiveAsync(cts.Token);

        // Act: Connect the N3FJP adapter to our mock hub
        var connectTask = realN3FjpAdapter.ConnectAsync("127.0.0.1", _tcpPort, cts.Token);

        // Accept the connection on the mock hub side
        using var hubClient = await _mockN3FjpHub.AcceptTcpClientAsync(cts.Token);
        await connectTask;

        // Give the adapter's read loop a moment to start
        await Task.Delay(100, cts.Token);

        // Send the N3FJP QSO notification from the mock Hub
        var stream = hubClient.GetStream();
        var messageBytes = Encoding.UTF8.GetBytes(n3FjpMessage + "\n");
        await stream.WriteAsync(messageBytes, cts.Token);
        await stream.FlushAsync(cts.Token);

        // Assert: Receive the UDP broadcast
        var udpResult = await udpReceiveTask;
        var receivedXml = Encoding.UTF8.GetString(udpResult.Buffer);

        // Parse the received XML and verify content
        var doc = XDocument.Parse(receivedXml);
        Assert.NotNull(doc.Root);
        Assert.Equal("contactinfo", doc.Root.Name.LocalName);

        var callElement = doc.Root.Element("call");
        var bandElement = doc.Root.Element("band");
        var modeElement = doc.Root.Element("mode");
        var timestampElement = doc.Root.Element("timestamp");

        Assert.NotNull(callElement);
        Assert.NotNull(bandElement);
        Assert.NotNull(modeElement);
        Assert.NotNull(timestampElement);

        Assert.Equal(expectedCallsign, callElement!.Value);
        Assert.Equal("14", bandElement!.Value); // 20M converts to 14 (MHz) in N1MM+ format
        Assert.Equal("USB", modeElement!.Value); // SSB converts to USB in N1MM+ format
        Assert.Equal("2024-06-22 18:30:00", timestampElement!.Value);

        // Cleanup
        await router.StopAsync();
        await realN3FjpAdapter.DisconnectAsync();
        realN3FjpAdapter.Dispose();
        n1MmAdapter.Dispose();
    }

    /// <summary>
    /// Gets an available TCP/UDP port by binding to port 0 and reading the assigned port.
    /// </summary>
    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
