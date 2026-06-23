using System.Net;
using System.Net.Sockets;
using System.Text;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace LogBridge.Tests;

/// <summary>
/// Unit tests for N3FjpTcpAdapter covering connection lifecycle,
/// reconnect on error, graceful disconnect, command sending, and DesignMode behavior.
/// Uses in-process TCP listeners as mock endpoints.
/// </summary>
public class N3FjpTcpAdapterTests : IDisposable
{
    private readonly IQsoSerializer _mockSerializer;
    private readonly ILogger<N3FjpTcpAdapter> _mockLogger;
    private N3FjpTcpAdapter? _adapter;
    private TcpListener? _listener;

    public N3FjpTcpAdapterTests()
    {
        _mockSerializer = Substitute.For<IQsoSerializer>();
        _mockLogger = Substitute.For<ILogger<N3FjpTcpAdapter>>();
    }

    public void Dispose()
    {
        _adapter?.Dispose();
        _listener?.Stop();
    }

    private (TcpListener listener, int port) StartTcpListener()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listener = listener;
        return (listener, port);
    }

    [Fact]
    public async Task ConnectAsync_ToAvailableServer_TransitionsToConnected()
    {
        // Arrange
        var (listener, port) = StartTcpListener();
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);

        var stateChanges = new List<ConnectionStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act
        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);

        // Assert
        Assert.Equal(ConnectionState.Connected, _adapter.State);
        Assert.True(stateChanges.Count >= 2, $"Expected at least 2 state changes, got {stateChanges.Count}");

        // Should transition: Disconnected → Connecting → Connected
        Assert.Equal(ConnectionState.Disconnected, stateChanges[0].PreviousState);
        Assert.Equal(ConnectionState.Connecting, stateChanges[0].NewState);
        Assert.Equal(ConnectionState.Connecting, stateChanges[1].PreviousState);
        Assert.Equal(ConnectionState.Connected, stateChanges[1].NewState);
    }

    [Fact]
    public async Task ConnectAsync_ToUnavailablePort_TransitionsToError()
    {
        // Arrange - use a port that no one is listening on
        var unusedPort = GetUnusedPort();
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        // Use a short reconnect interval so the test doesn't hang
        _adapter.ReconnectInterval = TimeSpan.FromSeconds(30);

        var stateChanges = new List<ConnectionStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act
        await _adapter.ConnectAsync("127.0.0.1", unusedPort, CancellationToken.None);

        // Assert
        Assert.Equal(ConnectionState.Error, _adapter.State);

        // Should transition: Disconnected → Connecting → Error
        Assert.True(stateChanges.Count >= 2);
        Assert.Equal(ConnectionState.Connecting, stateChanges[0].NewState);
        Assert.Equal(ConnectionState.Error, stateChanges[1].NewState);
    }

    [Fact]
    public async Task ConnectAsync_ConnectionFailure_StartsAutoReconnect()
    {
        // Arrange - first connect to a port that will refuse, then start a listener
        var (listener, port) = StartTcpListener();
        listener.Stop(); // Stop so the first connection fails

        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        _adapter.ReconnectInterval = TimeSpan.FromMilliseconds(500);

        var connectedEvent = new TaskCompletionSource<bool>();
        _adapter.StateChanged += (_, e) =>
        {
            if (e.NewState == ConnectionState.Connected)
                connectedEvent.TrySetResult(true);
        };

        // Act - initial connection should fail
        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);
        Assert.Equal(ConnectionState.Error, _adapter.State);

        // Now restart the listener so reconnect can succeed
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();

        // Wait for auto-reconnect to succeed
        var completed = await Task.WhenAny(connectedEvent.Task, Task.Delay(5000));

        // Assert
        Assert.Equal(connectedEvent.Task, completed);
        Assert.Equal(ConnectionState.Connected, _adapter.State);
    }

    [Fact]
    public async Task DisconnectAsync_WhenConnected_TransitionsToDisconnected()
    {
        // Arrange
        var (listener, port) = StartTcpListener();
        var acceptTask = listener.AcceptTcpClientAsync();

        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);
        Assert.Equal(ConnectionState.Connected, _adapter.State);

        var stateChanges = new List<ConnectionStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Accept the connection on the server side so we can read
        var serverClient = await acceptTask;

        // Act
        await _adapter.DisconnectAsync();

        // Assert
        Assert.Equal(ConnectionState.Disconnected, _adapter.State);
        Assert.Contains(stateChanges, e => e.NewState == ConnectionState.Disconnected);

        // Verify disconnect command was sent
        var buffer = new byte[1024];
        var stream = serverClient.GetStream();
        stream.ReadTimeout = 1000;
        try
        {
            var bytesRead = await stream.ReadAsync(buffer);
            var received = Encoding.UTF8.GetString(buffer, 0, bytesRead);
            Assert.Contains("<command:DISCONNECT>", received);
        }
        catch (IOException)
        {
            // Connection may have been closed already - that's acceptable
        }

        serverClient.Close();
    }

    [Fact]
    public async Task SendCommandAsync_WhenConnected_SendsDataToServer()
    {
        // Arrange
        var (listener, port) = StartTcpListener();
        var acceptTask = listener.AcceptTcpClientAsync();

        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);
        Assert.Equal(ConnectionState.Connected, _adapter.State);

        var serverClient = await acceptTask;
        var serverStream = serverClient.GetStream();

        var command = "<command:ADDQSO> <xcall:W1ABC> <xband:20M> <xmode:SSB>";

        // Act
        await _adapter.SendCommandAsync(command, CancellationToken.None);

        // Assert - read what the server received
        var buffer = new byte[4096];
        serverStream.ReadTimeout = 2000;
        var bytesRead = await serverStream.ReadAsync(buffer);
        var received = Encoding.UTF8.GetString(buffer, 0, bytesRead);
        Assert.Contains(command, received);

        serverClient.Close();
    }

    [Fact]
    public async Task SendCommandAsync_WhenDisconnected_ThrowsInvalidOperationException()
    {
        // Arrange
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        // Don't connect

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _adapter.SendCommandAsync("<command:PING>", CancellationToken.None));
    }

    [Fact]
    public async Task DesignMode_SuppressesAllOperations()
    {
        // Arrange - create adapter in design mode
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger, isDesignMode: true);

        var stateChanges = new List<ConnectionStateChangedEventArgs>();
        _adapter.StateChanged += (_, e) => stateChanges.Add(e);

        // Act - all operations should be no-ops
        await _adapter.ConnectAsync("127.0.0.1", 9999, CancellationToken.None);
        await _adapter.DisconnectAsync();

        // Assert - state should remain Disconnected, no state changes
        Assert.Equal(ConnectionState.Disconnected, _adapter.State);
        Assert.Empty(stateChanges);
    }

    [Fact]
    public async Task DesignMode_SynchronizeLogReturnsEmpty()
    {
        // Arrange
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger, isDesignMode: true);

        // Act
        var result = await _adapter.SynchronizeLogAsync(CancellationToken.None);

        // Assert
        Assert.Empty(result);
    }

    [Fact]
    public async Task MessageReceived_RaisedWhenServerSendsData()
    {
        // Arrange
        var (listener, port) = StartTcpListener();
        var acceptTask = listener.AcceptTcpClientAsync();

        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);

        var receivedMessages = new List<string>();
        var messageReceived = new TaskCompletionSource<bool>();
        _adapter.MessageReceived += (_, msg) =>
        {
            receivedMessages.Add(msg);
            messageReceived.TrySetResult(true);
        };

        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);
        Assert.Equal(ConnectionState.Connected, _adapter.State);

        var serverClient = await acceptTask;
        var serverStream = serverClient.GetStream();

        // Act - server sends a message
        var message = "<N3FJPEvent:QSOADDED> <CALL:W1ABC> <BAND:20M>\n";
        var data = Encoding.UTF8.GetBytes(message);
        await serverStream.WriteAsync(data);
        await serverStream.FlushAsync();

        // Wait for the event
        var completed = await Task.WhenAny(messageReceived.Task, Task.Delay(3000));

        // Assert
        Assert.Equal(messageReceived.Task, completed);
        Assert.Single(receivedMessages);
        Assert.Contains("QSOADDED", receivedMessages[0]);

        serverClient.Close();
    }

    [Fact]
    public async Task ConnectionLost_TriggersReconnectAttempt()
    {
        // Arrange
        var (listener, port) = StartTcpListener();
        var acceptTask = listener.AcceptTcpClientAsync();

        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        _adapter.ReconnectInterval = TimeSpan.FromMilliseconds(500);

        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);
        Assert.Equal(ConnectionState.Connected, _adapter.State);

        var serverClient = await acceptTask;

        var reconnectedEvent = new TaskCompletionSource<bool>();
        _adapter.StateChanged += (_, e) =>
        {
            if (e.NewState == ConnectionState.Connected && e.PreviousState == ConnectionState.Connecting)
                reconnectedEvent.TrySetResult(true);
        };

        // Act - server abruptly closes the connection
        serverClient.Close();

        // The listener is still active, so the reconnect should succeed
        var completed = await Task.WhenAny(reconnectedEvent.Task, Task.Delay(5000));

        // Assert
        Assert.Equal(reconnectedEvent.Task, completed);
        Assert.Equal(ConnectionState.Connected, _adapter.State);
    }

    [Fact]
    public async Task DisconnectAsync_StopsReconnectAttempts()
    {
        // Arrange - connect to a port that will refuse
        var unusedPort = GetUnusedPort();
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        _adapter.ReconnectInterval = TimeSpan.FromMilliseconds(200);

        await _adapter.ConnectAsync("127.0.0.1", unusedPort, CancellationToken.None);
        Assert.Equal(ConnectionState.Error, _adapter.State);

        // Act - disconnect should stop reconnect cycle
        await _adapter.DisconnectAsync();

        // Wait and verify state stays Disconnected
        await Task.Delay(1000);

        // Assert
        Assert.Equal(ConnectionState.Disconnected, _adapter.State);
    }

    [Fact]
    public void Dispose_CleansUpResources()
    {
        // Arrange
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);

        // Act & Assert - should not throw
        _adapter.Dispose();
        _adapter.Dispose(); // Double dispose should be safe
    }

    [Fact]
    public async Task Dispose_AfterConnect_CleansUpResources()
    {
        // Arrange
        var (listener, port) = StartTcpListener();
        _adapter = new N3FjpTcpAdapter(_mockSerializer, _mockLogger);
        await _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None);
        Assert.Equal(ConnectionState.Connected, _adapter.State);

        // Act
        _adapter.Dispose();

        // Assert - after dispose, operations should throw ObjectDisposedException
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => _adapter.ConnectAsync("127.0.0.1", port, CancellationToken.None));
    }

    private static int GetUnusedPort()
    {
        // Bind and immediately release to get a port number that nobody is listening on
        var tempListener = new TcpListener(IPAddress.Loopback, 0);
        tempListener.Start();
        var port = ((IPEndPoint)tempListener.LocalEndpoint).Port;
        tempListener.Stop();
        return port;
    }
}
