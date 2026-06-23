using System.Net;
using System.Net.Sockets;
using System.Text;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using LogBridge.Core.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace LogBridge.Tests;

/// <summary>
/// Unit tests for N1MmUdpAdapter covering port binding, datagram reception,
/// malformed datagram handling, broadcast, and port release.
/// </summary>
public class N1MmUdpAdapterTests : IDisposable
{
    private readonly IQsoSerializer _mockSerializer;
    private readonly ILogger<N1MmUdpAdapter> _mockLogger;
    private readonly BridgeConfiguration _config;
    private N1MmUdpAdapter? _adapter;

    public N1MmUdpAdapterTests()
    {
        _mockSerializer = Substitute.For<IQsoSerializer>();
        _mockLogger = Substitute.For<ILogger<N1MmUdpAdapter>>();
        _config = new BridgeConfiguration
        {
            N1MmBroadcastPort = 0, // Will be assigned a specific port per test
            N1MmBroadcastDestinations = new List<string> { "127.0.0.1" }
        };
    }

    public void Dispose()
    {
        _adapter?.Dispose();
    }

    private static int GetAvailablePort()
    {
        using var temp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)temp.Client.LocalEndPoint!).Port;
    }

    [Fact]
    public async Task StartListeningAsync_BindsPort_AndTransitionsToListening()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);
        var stateChanges = new List<ListenerStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act
        await _adapter.StartListeningAsync(port, CancellationToken.None);

        // Assert
        Assert.Equal(ListenerState.Listening, _adapter.State);
        Assert.Single(stateChanges);
        Assert.Equal(ListenerState.Inactive, stateChanges[0].PreviousState);
        Assert.Equal(ListenerState.Listening, stateChanges[0].NewState);

        // Cleanup
        await _adapter.StopAsync();
    }

    [Fact]
    public async Task StartListeningAsync_PortUnavailable_TransitionsToFaulted()
    {
        // Arrange - bind the port first so it's unavailable
        var port = GetAvailablePort();
        using var blocker = new UdpClient(port);

        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);
        var stateChanges = new List<ListenerStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act
        await _adapter.StartListeningAsync(port, CancellationToken.None);

        // Assert
        Assert.Equal(ListenerState.Faulted, _adapter.State);
        Assert.Single(stateChanges);
        Assert.Equal(ListenerState.Inactive, stateChanges[0].PreviousState);
        Assert.Equal(ListenerState.Faulted, stateChanges[0].NewState);
    }

    [Fact]
    public async Task StopAsync_ReleasesPort_AndTransitionsToInactive()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);
        await _adapter.StartListeningAsync(port, CancellationToken.None);
        Assert.Equal(ListenerState.Listening, _adapter.State);

        var stateChanges = new List<ListenerStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act
        await _adapter.StopAsync();

        // Assert
        Assert.Equal(ListenerState.Inactive, _adapter.State);
        Assert.Single(stateChanges);
        Assert.Equal(ListenerState.Listening, stateChanges[0].PreviousState);
        Assert.Equal(ListenerState.Inactive, stateChanges[0].NewState);

        // Verify port is released - we should be able to bind it again
        using var rebound = new UdpClient(port);
        Assert.NotNull(rebound);
    }

    [Fact]
    public async Task StopAsync_CompletesWithin2Seconds()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);
        await _adapter.StartListeningAsync(port, CancellationToken.None);

        // Act
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await _adapter.StopAsync();
        stopwatch.Stop();

        // Assert
        Assert.True(stopwatch.ElapsedMilliseconds < 2000,
            $"StopAsync took {stopwatch.ElapsedMilliseconds}ms, expected < 2000ms");
    }

    [Fact]
    public async Task ReceiveDatagram_ValidContactInfo_RaisesDatagramReceived()
    {
        // Arrange
        var port = GetAvailablePort();
        _config.N1MmBroadcastPort = port;
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        DatagramReceivedEventArgs? receivedArgs = null;
        var receivedEvent = new TaskCompletionSource<bool>();
        _adapter.DatagramReceived += (_, e) =>
        {
            receivedArgs = e;
            receivedEvent.TrySetResult(true);
        };

        await _adapter.StartListeningAsync(port, CancellationToken.None);

        var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<contactinfo><call>W1ABC</call><band>20M</band><mode>SSB</mode><timestamp>2024-06-22 18:30:00</timestamp></contactinfo>";

        // Act - send a datagram to the listener
        using var sender = new UdpClient();
        var data = Encoding.UTF8.GetBytes(xml);
        await sender.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Loopback, port));

        // Wait for the event with timeout
        var completed = await Task.WhenAny(receivedEvent.Task, Task.Delay(3000));

        // Assert
        Assert.Equal(receivedEvent.Task, completed);
        Assert.NotNull(receivedArgs);
        Assert.Equal(N1MmMessageType.ContactInfo, receivedArgs!.MessageType);
        Assert.Contains("<call>W1ABC</call>", receivedArgs.RawXml);

        await _adapter.StopAsync();
    }

    [Fact]
    public async Task ReceiveDatagram_ValidContactReplace_RaisesDatagramReceived()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        DatagramReceivedEventArgs? receivedArgs = null;
        var receivedEvent = new TaskCompletionSource<bool>();
        _adapter.DatagramReceived += (_, e) =>
        {
            receivedArgs = e;
            receivedEvent.TrySetResult(true);
        };

        await _adapter.StartListeningAsync(port, CancellationToken.None);

        var xml = "<contactreplace><call>W1ABC</call><band>20M</band><mode>SSB</mode><timestamp>2024-06-22 18:30:00</timestamp></contactreplace>";

        // Act
        using var sender = new UdpClient();
        var data = Encoding.UTF8.GetBytes(xml);
        await sender.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Loopback, port));

        var completed = await Task.WhenAny(receivedEvent.Task, Task.Delay(3000));

        // Assert
        Assert.Equal(receivedEvent.Task, completed);
        Assert.NotNull(receivedArgs);
        Assert.Equal(N1MmMessageType.ContactReplace, receivedArgs!.MessageType);

        await _adapter.StopAsync();
    }

    [Fact]
    public async Task ReceiveDatagram_ValidContactDelete_RaisesDatagramReceived()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        DatagramReceivedEventArgs? receivedArgs = null;
        var receivedEvent = new TaskCompletionSource<bool>();
        _adapter.DatagramReceived += (_, e) =>
        {
            receivedArgs = e;
            receivedEvent.TrySetResult(true);
        };

        await _adapter.StartListeningAsync(port, CancellationToken.None);

        var xml = "<contactdelete><call>W1ABC</call><band>20M</band><mode>SSB</mode><timestamp>2024-06-22 18:30:00</timestamp></contactdelete>";

        // Act
        using var sender = new UdpClient();
        var data = Encoding.UTF8.GetBytes(xml);
        await sender.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Loopback, port));

        var completed = await Task.WhenAny(receivedEvent.Task, Task.Delay(3000));

        // Assert
        Assert.Equal(receivedEvent.Task, completed);
        Assert.NotNull(receivedArgs);
        Assert.Equal(N1MmMessageType.ContactDelete, receivedArgs!.MessageType);

        await _adapter.StopAsync();
    }

    [Fact]
    public async Task ReceiveDatagram_ValidRadioInfo_RaisesDatagramReceived()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        DatagramReceivedEventArgs? receivedArgs = null;
        var receivedEvent = new TaskCompletionSource<bool>();
        _adapter.DatagramReceived += (_, e) =>
        {
            receivedArgs = e;
            receivedEvent.TrySetResult(true);
        };

        await _adapter.StartListeningAsync(port, CancellationToken.None);

        var xml = "<radioinfo><StationName>Station1</StationName><Freq>14250</Freq></radioinfo>";

        // Act
        using var sender = new UdpClient();
        var data = Encoding.UTF8.GetBytes(xml);
        await sender.SendAsync(data, data.Length, new IPEndPoint(IPAddress.Loopback, port));

        var completed = await Task.WhenAny(receivedEvent.Task, Task.Delay(3000));

        // Assert
        Assert.Equal(receivedEvent.Task, completed);
        Assert.NotNull(receivedArgs);
        Assert.Equal(N1MmMessageType.RadioInfo, receivedArgs!.MessageType);

        await _adapter.StopAsync();
    }

    [Fact]
    public async Task ReceiveDatagram_MalformedXml_DiscardsAndContinuesListening()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        var receivedCount = 0;
        var secondReceived = new TaskCompletionSource<bool>();
        _adapter.DatagramReceived += (_, e) =>
        {
            receivedCount++;
            if (receivedCount == 1) secondReceived.TrySetResult(true);
        };

        await _adapter.StartListeningAsync(port, CancellationToken.None);

        // Act - send malformed XML first
        using var sender = new UdpClient();
        var malformed = Encoding.UTF8.GetBytes("this is not xml at all <>");
        await sender.SendAsync(malformed, malformed.Length, new IPEndPoint(IPAddress.Loopback, port));

        // Small delay to let the malformed datagram be processed
        await Task.Delay(200);

        // Then send a valid datagram
        var valid = Encoding.UTF8.GetBytes("<contactinfo><call>W1ABC</call></contactinfo>");
        await sender.SendAsync(valid, valid.Length, new IPEndPoint(IPAddress.Loopback, port));

        var completed = await Task.WhenAny(secondReceived.Task, Task.Delay(3000));

        // Assert - the adapter continued listening after the malformed datagram
        Assert.Equal(secondReceived.Task, completed);
        Assert.Equal(1, receivedCount); // Only the valid one triggered the event

        await _adapter.StopAsync();
    }

    [Fact]
    public async Task ReceiveDatagram_UnrecognizedRootElement_DiscardsAndContinuesListening()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        var receivedCount = 0;
        var secondReceived = new TaskCompletionSource<bool>();
        _adapter.DatagramReceived += (_, e) =>
        {
            receivedCount++;
            if (receivedCount == 1) secondReceived.TrySetResult(true);
        };

        await _adapter.StartListeningAsync(port, CancellationToken.None);

        // Act - send valid XML with unrecognized root element
        using var sender = new UdpClient();
        var unrecognized = Encoding.UTF8.GetBytes("<unknowntype><call>W1ABC</call></unknowntype>");
        await sender.SendAsync(unrecognized, unrecognized.Length, new IPEndPoint(IPAddress.Loopback, port));

        await Task.Delay(200);

        // Then send a valid datagram
        var valid = Encoding.UTF8.GetBytes("<radioinfo><Freq>14250</Freq></radioinfo>");
        await sender.SendAsync(valid, valid.Length, new IPEndPoint(IPAddress.Loopback, port));

        var completed = await Task.WhenAny(secondReceived.Task, Task.Delay(3000));

        // Assert
        Assert.Equal(secondReceived.Task, completed);
        Assert.Equal(1, receivedCount);

        await _adapter.StopAsync();
    }

    [Fact]
    public async Task BroadcastAsync_SendsToConfiguredDestinations()
    {
        // Arrange
        var port = GetAvailablePort();
        _config.N1MmBroadcastPort = port;
        _config.N1MmBroadcastDestinations = new List<string> { "127.0.0.1" };

        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        // Set up a listener to receive the broadcast
        using var receiver = new UdpClient(port);
        var receiveTask = receiver.ReceiveAsync();

        var xml = "<contactinfo><call>W1ABC</call><band>20M</band><mode>SSB</mode><timestamp>2024-06-22 18:30:00</timestamp></contactinfo>";

        // Act
        await _adapter.BroadcastAsync(xml, CancellationToken.None);

        // Assert
        var completed = await Task.WhenAny(receiveTask, Task.Delay(3000));
        Assert.Equal(receiveTask, completed);

        var result = await receiveTask;
        var received = Encoding.UTF8.GetString(result.Buffer);
        Assert.Equal(xml, received);
    }

    [Fact]
    public async Task BroadcastAsync_EmptyDatagram_DoesNotSend()
    {
        // Arrange
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);

        // Act & Assert - should not throw
        await _adapter.BroadcastAsync("", CancellationToken.None);
        await _adapter.BroadcastAsync(null!, CancellationToken.None);
    }

    [Fact]
    public async Task StopAsync_WhenNotListening_DoesNothing()
    {
        // Arrange
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);
        var stateChanges = new List<ListenerStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act
        await _adapter.StopAsync();

        // Assert
        Assert.Equal(ListenerState.Inactive, _adapter.State);
        Assert.Empty(stateChanges);
    }

    [Fact]
    public async Task Dispose_ReleasesResources()
    {
        // Arrange
        var port = GetAvailablePort();
        _adapter = new N1MmUdpAdapter(_mockSerializer, _config, _mockLogger);
        await _adapter.StartListeningAsync(port, CancellationToken.None);

        // Act
        _adapter.Dispose();

        // Small delay to allow socket cleanup
        await Task.Delay(100);

        // Assert - port should be released, we can rebind
        using var rebound = new UdpClient(port);
        Assert.NotNull(rebound);
    }
}
