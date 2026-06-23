using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LogBridge.Core.Services;

namespace LogBridge.IntegrationTests;

/// <summary>
/// Integration tests for Chat Server with multiple concurrent TCP clients.
/// Validates broadcast delivery, private messaging, disconnect notifications,
/// and concurrent message handling.
/// Requirements: 16.3
/// </summary>
public class ChatConcurrentClientsTests : IAsyncLifetime
{
    private ChatServer _chatServer = null!;
    private int _port;
    private CancellationTokenSource _cts = null!;

    public async Task InitializeAsync()
    {
        _cts = new CancellationTokenSource();
        _chatServer = new ChatServer();
        _port = GetRandomPort();
        await _chatServer.StartAsync(_port, _cts.Token);
        // Give the server time to start accepting connections
        await Task.Delay(150);
    }

    public async Task DisposeAsync()
    {
        await _chatServer.StopAsync();
        _chatServer.Dispose();
        _cts.Cancel();
        _cts.Dispose();
    }

    [Fact]
    public async Task BroadcastMessage_DeliveredToAllOtherClients()
    {
        // Arrange: connect 3 clients
        using var client1 = await ConnectAndRegisterAsync("W1ABC", "20M");
        using var client2 = await ConnectAndRegisterAsync("W2XYZ", "40M");
        using var client3 = await ConnectAndRegisterAsync("K3DEF", "15M");

        // Drain any clientJoined notifications
        await DrainMessagesAsync(client1);
        await DrainMessagesAsync(client2);
        await DrainMessagesAsync(client3);

        // Act: client1 sends a broadcast message
        await SendJsonLineAsync(client1.Client, new { type = "message", content = "Hello everyone!" });

        // Assert: all clients (including sender) receive the chat message
        var msg1 = await client1.ReadMessageAsync(2000);
        var msg2 = await client2.ReadMessageAsync(2000);
        var msg3 = await client3.ReadMessageAsync(2000);

        AssertChatMessage(msg1, "W1ABC", "20M", "Hello everyone!", isPrivate: false);
        AssertChatMessage(msg2, "W1ABC", "20M", "Hello everyone!", isPrivate: false);
        AssertChatMessage(msg3, "W1ABC", "20M", "Hello everyone!", isPrivate: false);
    }

    [Fact]
    public async Task PrivateMessage_DeliveredOnlyToTargetAndSender()
    {
        // Arrange: connect 3 clients
        using var client1 = await ConnectAndRegisterAsync("W1ABC", "20M");
        using var client2 = await ConnectAndRegisterAsync("W2XYZ", "40M");
        using var client3 = await ConnectAndRegisterAsync("K3DEF", "15M");

        // Drain clientJoined notifications
        await DrainMessagesAsync(client1);
        await DrainMessagesAsync(client2);
        await DrainMessagesAsync(client3);

        // Act: client1 sends a private message to client2
        await SendJsonLineAsync(client1.Client, new { type = "private", target = "W2XYZ", content = "Secret message" });

        // Assert: client2 (target) receives the private message
        var msg2 = await client2.ReadMessageAsync(2000);
        AssertChatMessage(msg2, "W1ABC", "20M", "Secret message", isPrivate: true, target: "W2XYZ");

        // Assert: client1 (sender) receives confirmation
        var msg1 = await client1.ReadMessageAsync(2000);
        AssertChatMessage(msg1, "W1ABC", "20M", "Secret message", isPrivate: true, target: "W2XYZ");

        // Assert: client3 does NOT receive the message (wait briefly)
        var msg3 = await client3.ReadMessageAsync(500);
        Assert.Null(msg3);
    }

    [Fact]
    public async Task ClientDisconnect_OthersReceiveClientLeftNotification()
    {
        // Arrange: connect 3 clients
        using var client1 = await ConnectAndRegisterAsync("W1ABC", "20M");
        using var client2 = await ConnectAndRegisterAsync("W2XYZ", "40M");
        using var client3 = await ConnectAndRegisterAsync("K3DEF", "15M");

        // Drain clientJoined notifications
        await DrainMessagesAsync(client1);
        await DrainMessagesAsync(client2);
        await DrainMessagesAsync(client3);

        // Act: client2 disconnects by closing the connection
        client2.Client.Close();

        // Give the server time to detect the disconnect and notify others
        await Task.Delay(200);

        // Assert: client1 and client3 receive clientLeft notification
        var notification1 = await client1.ReadMessageAsync(2000);
        var notification3 = await client3.ReadMessageAsync(2000);

        Assert.NotNull(notification1);
        Assert.Equal("clientLeft", notification1!["type"]?.GetValue<string>());
        Assert.Equal("W2XYZ", notification1["callsign"]?.GetValue<string>());

        Assert.NotNull(notification3);
        Assert.Equal("clientLeft", notification3!["type"]?.GetValue<string>());
        Assert.Equal("W2XYZ", notification3["callsign"]?.GetValue<string>());
    }

    [Fact]
    public async Task ConcurrentMessages_NoMessagesLost()
    {
        // Arrange: connect 4 clients
        using var client1 = await ConnectAndRegisterAsync("W1ABC", "20M");
        using var client2 = await ConnectAndRegisterAsync("W2XYZ", "40M");
        using var client3 = await ConnectAndRegisterAsync("K3DEF", "15M");
        using var client4 = await ConnectAndRegisterAsync("N4GHI", "10M");

        // Drain clientJoined notifications
        await DrainMessagesAsync(client1);
        await DrainMessagesAsync(client2);
        await DrainMessagesAsync(client3);
        await DrainMessagesAsync(client4);

        // Act: all clients send messages concurrently
        var sendTasks = new[]
        {
            SendJsonLineAsync(client1.Client, new { type = "message", content = "From W1ABC" }),
            SendJsonLineAsync(client2.Client, new { type = "message", content = "From W2XYZ" }),
            SendJsonLineAsync(client3.Client, new { type = "message", content = "From K3DEF" }),
            SendJsonLineAsync(client4.Client, new { type = "message", content = "From N4GHI" }),
        };
        await Task.WhenAll(sendTasks);

        // Assert: each client should receive all 4 broadcast messages (including their own)
        var messages1 = await CollectMessagesAsync(client1, expectedCount: 4, timeout: 5000);
        var messages2 = await CollectMessagesAsync(client2, expectedCount: 4, timeout: 5000);
        var messages3 = await CollectMessagesAsync(client3, expectedCount: 4, timeout: 5000);
        var messages4 = await CollectMessagesAsync(client4, expectedCount: 4, timeout: 5000);

        // Verify all 4 messages received by each client
        Assert.Equal(4, messages1.Count);
        Assert.Equal(4, messages2.Count);
        Assert.Equal(4, messages3.Count);
        Assert.Equal(4, messages4.Count);

        // Verify the content is from all 4 senders
        var contents1 = messages1.Select(m => m!["content"]?.GetValue<string>()).OrderBy(c => c).ToList();
        Assert.Contains("From K3DEF", contents1);
        Assert.Contains("From N4GHI", contents1);
        Assert.Contains("From W1ABC", contents1);
        Assert.Contains("From W2XYZ", contents1);
    }

    [Fact]
    public async Task Registration_ClientJoinedNotificationSentToOthers()
    {
        // Arrange: connect first client
        using var client1 = await ConnectAndRegisterAsync("W1ABC", "20M");

        // Drain any initial messages
        await DrainMessagesAsync(client1);

        // Act: connect second client
        using var client2 = await ConnectAndRegisterAsync("W2XYZ", "40M");

        // Assert: client1 receives clientJoined notification
        var notification = await client1.ReadMessageAsync(2000);
        Assert.NotNull(notification);
        Assert.Equal("clientJoined", notification!["type"]?.GetValue<string>());
        Assert.Equal("W2XYZ", notification["callsign"]?.GetValue<string>());
        Assert.Equal("40M", notification["band"]?.GetValue<string>());
    }

    #region Helper Classes and Methods

    /// <summary>
    /// Wrapper around TcpClient that provides buffered line reading
    /// without relying on cancellation tokens (which kill the socket).
    /// </summary>
    private sealed class TestChatClient : IDisposable
    {
        public TcpClient Client { get; }
        private readonly NetworkStream _stream;
        private readonly StringBuilder _buffer = new();
        private readonly byte[] _readBuffer = new byte[4096];

        public TestChatClient(TcpClient client)
        {
            Client = client;
            _stream = client.GetStream();
        }

        /// <summary>
        /// Reads a single JSON line from the stream, using polling to avoid
        /// cancellation-based reads that close the socket.
        /// Returns null if no complete line arrives within the timeout.
        /// </summary>
        public async Task<JsonNode?> ReadMessageAsync(int timeoutMs)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

            while (DateTime.UtcNow < deadline)
            {
                // Check if we already have a complete line in the buffer
                var bufferStr = _buffer.ToString();
                var newlineIdx = bufferStr.IndexOf('\n');
                if (newlineIdx >= 0)
                {
                    var line = bufferStr[..newlineIdx].Trim();
                    _buffer.Clear();
                    _buffer.Append(bufferStr[(newlineIdx + 1)..]);
                    if (!string.IsNullOrEmpty(line))
                    {
                        return JsonNode.Parse(line);
                    }
                }

                // Poll for available data without blocking indefinitely
                if (Client.Available > 0)
                {
                    var bytesRead = await _stream.ReadAsync(_readBuffer, 0, _readBuffer.Length);
                    if (bytesRead == 0) return null; // Connection closed
                    _buffer.Append(Encoding.UTF8.GetString(_readBuffer, 0, bytesRead));
                }
                else
                {
                    // Brief sleep to avoid busy-waiting
                    await Task.Delay(20);
                }
            }

            // Final check of buffer before giving up
            var finalStr = _buffer.ToString();
            var finalIdx = finalStr.IndexOf('\n');
            if (finalIdx >= 0)
            {
                var line = finalStr[..finalIdx].Trim();
                _buffer.Clear();
                _buffer.Append(finalStr[(finalIdx + 1)..]);
                if (!string.IsNullOrEmpty(line))
                {
                    return JsonNode.Parse(line);
                }
            }

            return null;
        }

        public void Dispose()
        {
            try { Client.Close(); } catch { }
            try { Client.Dispose(); } catch { }
        }
    }

    private static int GetRandomPort()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task<TestChatClient> ConnectAndRegisterAsync(string callsign, string band)
    {
        var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _port);
        var client = new TestChatClient(tcpClient);

        // Send registration
        await SendJsonLineAsync(tcpClient, new { type = "register", callsign, band });

        // Wait for ack
        var ack = await client.ReadMessageAsync(2000);
        Assert.NotNull(ack);
        Assert.Equal("ack", ack!["type"]?.GetValue<string>());
        Assert.Equal("registered", ack["action"]?.GetValue<string>());

        return client;
    }

    private static async Task SendJsonLineAsync(TcpClient client, object message)
    {
        var json = JsonSerializer.Serialize(message, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        var data = Encoding.UTF8.GetBytes(json + "\n");
        var stream = client.GetStream();
        await stream.WriteAsync(data);
        await stream.FlushAsync();
    }

    private static async Task DrainMessagesAsync(TestChatClient client)
    {
        // Read and discard all pending messages with a short timeout
        while (true)
        {
            var msg = await client.ReadMessageAsync(300);
            if (msg == null) break;
        }
    }

    private static async Task<List<JsonNode?>> CollectMessagesAsync(TestChatClient client, int expectedCount, int timeout)
    {
        var messages = new List<JsonNode?>();
        var deadline = DateTime.UtcNow.AddMilliseconds(timeout);

        while (messages.Count < expectedCount && DateTime.UtcNow < deadline)
        {
            var remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
            if (remaining <= 0) break;

            var msg = await client.ReadMessageAsync(Math.Min(remaining, 1000));
            if (msg != null)
            {
                messages.Add(msg);
            }
            else if (messages.Count < expectedCount)
            {
                // Brief wait and try again
                await Task.Delay(50);
            }
        }

        return messages;
    }

    private static void AssertChatMessage(JsonNode? msg, string expectedSender, string expectedBand,
        string expectedContent, bool isPrivate, string? target = null)
    {
        Assert.NotNull(msg);
        Assert.Equal("chat", msg!["type"]?.GetValue<string>());
        Assert.Equal(expectedSender, msg["sender"]?.GetValue<string>());
        Assert.Equal(expectedBand, msg["band"]?.GetValue<string>());
        Assert.Equal(expectedContent, msg["content"]?.GetValue<string>());
        Assert.Equal(isPrivate, msg["isPrivate"]?.GetValue<bool>());
        Assert.NotNull(msg["timestamp"]?.GetValue<string>());

        if (target != null)
        {
            Assert.Equal(target, msg["target"]?.GetValue<string>());
        }
    }

    #endregion
}
