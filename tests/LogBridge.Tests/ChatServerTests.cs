using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LogBridge.Core.Events;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Unit tests for ChatServer covering client disconnect cleanup, band update notification,
/// message history, duplicate callsign rejection, and private message error handling.
/// Uses in-process TCP connections to a running ChatServer instance.
/// Requirements: 16.1
/// </summary>
public class ChatServerTests : IAsyncLifetime
{
    private ChatServer _server = null!;
    private int _port;
    private CancellationTokenSource _cts = null!;

    public async Task InitializeAsync()
    {
        _cts = new CancellationTokenSource();
        _server = new ChatServer();
        _port = GetRandomPort();
        await _server.StartAsync(_port, _cts.Token);
        // Small delay to ensure the server is fully listening
        await Task.Delay(100);
    }

    public async Task DisposeAsync()
    {
        await _server.StopAsync();
        _server.Dispose();
        _cts.Cancel();
        _cts.Dispose();
    }

    private static int GetRandomPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<TcpClient> ConnectAndRegisterAsync(int port, string callsign, string band, int timeoutMs = 5000)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();

        // Send registration
        var registerMsg = JsonSerializer.Serialize(new { type = "register", callsign, band });
        await SendLineAsync(stream, registerMsg);

        // Read ack (with timeout)
        var response = await ReadLineWithTimeoutAsync(stream, timeoutMs);
        if (response == null)
            throw new Exception($"No registration response received for {callsign}");

        var doc = JsonDocument.Parse(response);
        var msgType = doc.RootElement.GetProperty("type").GetString();
        if (msgType == "error")
        {
            var errorMsg = doc.RootElement.GetProperty("message").GetString();
            throw new InvalidOperationException($"Registration failed for {callsign}: {errorMsg}");
        }

        return client;
    }

    private static async Task SendLineAsync(NetworkStream stream, string line)
    {
        var data = Encoding.UTF8.GetBytes(line + "\n");
        await stream.WriteAsync(data);
        await stream.FlushAsync();
    }

    private static async Task<string?> ReadLineWithTimeoutAsync(NetworkStream stream, int timeoutMs = 3000)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var buffer = new StringBuilder();
        var byteBuffer = new byte[1];

        try
        {
            while (!cts.Token.IsCancellationRequested)
            {
                var readTask = stream.ReadAsync(byteBuffer, 0, 1, cts.Token);
                var bytesRead = await readTask;
                if (bytesRead == 0) return null; // Connection closed

                var ch = (char)byteBuffer[0];
                if (ch == '\n') return buffer.ToString();
                buffer.Append(ch);
            }
        }
        catch (OperationCanceledException)
        {
            // Timeout
        }
        catch (IOException)
        {
            // Connection may have been closed
        }

        return buffer.Length > 0 ? buffer.ToString() : null;
    }

    private static async Task<List<string>> ReadAllAvailableMessagesAsync(NetworkStream stream, int timeoutMs = 2000)
    {
        var messages = new List<string>();
        while (true)
        {
            var msg = await ReadLineWithTimeoutAsync(stream, timeoutMs);
            if (msg == null) break;
            messages.Add(msg);
        }
        return messages;
    }

    [Fact]
    public async Task ClientDisconnect_OtherClientsReceiveClientLeftNotification()
    {
        // Arrange: Connect two clients
        var client1 = await ConnectAndRegisterAsync(_port, "W1ABC", "20M");
        var client2 = await ConnectAndRegisterAsync(_port, "W2XYZ", "40M");
        var stream2 = client2.GetStream();

        // Client2 will receive "clientJoined" for client2 joining (from client1's perspective)
        // Client1 will receive "clientJoined" for client2 — consume it
        var stream1 = client1.GetStream();
        await ReadLineWithTimeoutAsync(stream1, 1000); // consume clientJoined notification on client1

        Assert.Equal(2, _server.ActiveClientCount);

        // Act: Client1 disconnects by closing the connection
        client1.Close();

        // Wait for server to process the disconnect
        await Task.Delay(500);

        // Assert: Client2 should receive "clientLeft" notification
        var notification = await ReadLineWithTimeoutAsync(stream2, 3000);
        Assert.NotNull(notification);
        var doc = JsonDocument.Parse(notification!);
        Assert.Equal("clientLeft", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("W1ABC", doc.RootElement.GetProperty("callsign").GetString());

        // ActiveClientCount should decrease
        Assert.Equal(1, _server.ActiveClientCount);

        client2.Close();
    }

    [Fact]
    public async Task BandUpdate_AllConnectedClientsReceiveBandChangedNotification()
    {
        // Arrange: Connect two clients
        var client1 = await ConnectAndRegisterAsync(_port, "W1ABC", "20M");
        var client2 = await ConnectAndRegisterAsync(_port, "W2XYZ", "40M");

        var stream1 = client1.GetStream();
        var stream2 = client2.GetStream();

        // Consume the "clientJoined" notification for client2 on client1's stream
        await ReadLineWithTimeoutAsync(stream1, 1000);

        // Act: Client1 sends a band update
        var bandUpdateMsg = JsonSerializer.Serialize(new { type = "bandUpdate", band = "80M" });
        await SendLineAsync(stream1, bandUpdateMsg);

        // Assert: Both clients should receive "bandChanged" notification
        var response1 = await ReadLineWithTimeoutAsync(stream1, 3000);
        var response2 = await ReadLineWithTimeoutAsync(stream2, 3000);

        Assert.NotNull(response1);
        Assert.NotNull(response2);

        var doc1 = JsonDocument.Parse(response1!);
        Assert.Equal("bandChanged", doc1.RootElement.GetProperty("type").GetString());
        Assert.Equal("W1ABC", doc1.RootElement.GetProperty("callsign").GetString());
        Assert.Equal("80M", doc1.RootElement.GetProperty("band").GetString());

        var doc2 = JsonDocument.Parse(response2!);
        Assert.Equal("bandChanged", doc2.RootElement.GetProperty("type").GetString());
        Assert.Equal("W1ABC", doc2.RootElement.GetProperty("callsign").GetString());
        Assert.Equal("80M", doc2.RootElement.GetProperty("band").GetString());

        client1.Close();
        client2.Close();
    }

    [Fact]
    public async Task GetRecentMessages_ReturnsCorrectNumberOfRecentMessages()
    {
        // Arrange: Connect a client and send several messages via BroadcastMessageAsync
        var client1 = await ConnectAndRegisterAsync(_port, "W1ABC", "20M");

        // Add messages to history via the server's public API
        for (int i = 1; i <= 5; i++)
        {
            await _server.BroadcastMessageAsync(new ChatMessage
            {
                SenderCallsign = "W1ABC",
                SenderBand = "20M",
                TimestampUtc = DateTime.UtcNow,
                Content = $"Message {i}"
            });
        }

        // Act: Get recent messages
        var recent3 = _server.GetRecentMessages(3);
        var recent10 = _server.GetRecentMessages(10);

        // Assert
        Assert.Equal(3, recent3.Count);
        Assert.Equal("Message 3", recent3[0].Content);
        Assert.Equal("Message 4", recent3[1].Content);
        Assert.Equal("Message 5", recent3[2].Content);

        Assert.Equal(5, recent10.Count);
        Assert.Equal("Message 1", recent10[0].Content);
        Assert.Equal("Message 5", recent10[4].Content);

        client1.Close();
    }

    [Fact]
    public async Task GetRecentMessages_CapsAt200Messages()
    {
        // Arrange: Add more than 200 messages
        for (int i = 1; i <= 210; i++)
        {
            await _server.BroadcastMessageAsync(new ChatMessage
            {
                SenderCallsign = "TEST",
                SenderBand = "20M",
                TimestampUtc = DateTime.UtcNow,
                Content = $"Msg{i}"
            });
        }

        // Act
        var all = _server.GetRecentMessages(300);

        // Assert: History is capped at 200
        Assert.Equal(200, all.Count);
        // The oldest message should be "Msg11" (first 10 were evicted)
        Assert.Equal("Msg11", all[0].Content);
        Assert.Equal("Msg210", all[199].Content);
    }

    [Fact]
    public async Task DuplicateCallsignRegistration_ReturnsError()
    {
        // Arrange: Register first client
        var client1 = await ConnectAndRegisterAsync(_port, "W1ABC", "20M");

        // Act: Try to register a second client with the same callsign
        var client2 = new TcpClient();
        await client2.ConnectAsync(IPAddress.Loopback, _port);
        var stream2 = client2.GetStream();

        var registerMsg = JsonSerializer.Serialize(new { type = "register", callsign = "W1ABC", band = "40M" });
        await SendLineAsync(stream2, registerMsg);

        // Read response
        var response = await ReadLineWithTimeoutAsync(stream2, 3000);

        // Assert: Should get an error response
        Assert.NotNull(response);
        var doc = JsonDocument.Parse(response!);
        Assert.Equal("error", doc.RootElement.GetProperty("type").GetString());
        var errorMessage = doc.RootElement.GetProperty("message").GetString();
        Assert.Contains("already in use", errorMessage, StringComparison.OrdinalIgnoreCase);

        // ActiveClientCount should still be 1
        Assert.Equal(1, _server.ActiveClientCount);

        client1.Close();
        client2.Close();
    }

    [Fact]
    public async Task PrivateMessage_ToNonConnectedCallsign_ReturnsError()
    {
        // Arrange: Connect one client
        var client1 = await ConnectAndRegisterAsync(_port, "W1ABC", "20M");
        var stream1 = client1.GetStream();

        // Act: Send a private message to a callsign that is not connected
        var privateMsg = JsonSerializer.Serialize(new { type = "private", target = "W9ZZZ", content = "Hello!" });
        await SendLineAsync(stream1, privateMsg);

        // Read response
        var response = await ReadLineWithTimeoutAsync(stream1, 3000);

        // Assert: Should get an error response
        Assert.NotNull(response);
        var doc = JsonDocument.Parse(response!);
        Assert.Equal("error", doc.RootElement.GetProperty("type").GetString());
        var errorMessage = doc.RootElement.GetProperty("message").GetString();
        Assert.Contains("W9ZZZ", errorMessage);
        Assert.Contains("not connected", errorMessage, StringComparison.OrdinalIgnoreCase);

        client1.Close();
    }
}
