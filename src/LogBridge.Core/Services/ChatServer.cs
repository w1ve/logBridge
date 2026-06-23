using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;

namespace LogBridge.Core.Services;

/// <summary>
/// TCP socket-based chat server using line-delimited JSON protocol.
/// Manages client registration, message broadcasting, private messaging,
/// band updates, and disconnection handling.
/// </summary>
public class ChatServer : IChatServer
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly ConcurrentDictionary<string, ConnectedClient> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ChatMessage> _messageHistory = new();
    private readonly object _historyLock = new();
    private const int MaxHistorySize = 200;
    private const int MaxCallsignLength = 12;
    private const int MaxBandLength = 10;
    private const int ClientTimeoutSeconds = 30;
    private bool _disposed;
    private Task? _acceptTask;
    private Timer? _timeoutTimer;

    /// <inheritdoc />
    public int ActiveClientCount => _clients.Count;

    /// <inheritdoc />
    public event EventHandler<ChatClientEventArgs>? ClientConnected;

    /// <inheritdoc />
    public event EventHandler<ChatClientEventArgs>? ClientDisconnected;

    /// <inheritdoc />
    public async Task StartAsync(int port, CancellationToken ct)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();

        // Start timeout detection timer (checks every 10 seconds)
        _timeoutTimer = new Timer(CheckClientTimeouts, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

        _acceptTask = AcceptClientsAsync(_cts.Token);
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        _timeoutTimer?.Dispose();
        _timeoutTimer = null;

        _cts?.Cancel();
        _listener?.Stop();

        // Disconnect all clients gracefully
        foreach (var kvp in _clients)
        {
            await DisconnectClientAsync(kvp.Value, notify: false);
        }
        _clients.Clear();

        if (_acceptTask != null)
        {
            try
            {
                await _acceptTask;
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown
            }
        }
    }

    /// <inheritdoc />
    public async Task BroadcastMessageAsync(ChatMessage message)
    {
        AddToHistory(message);

        var json = SerializeChatMessage(message);
        var tasks = new List<Task>();

        foreach (var kvp in _clients)
        {
            tasks.Add(SendLineAsync(kvp.Value, json));
        }

        await Task.WhenAll(tasks);
    }

    /// <inheritdoc />
    public async Task SendPrivateMessageAsync(string targetCallsign, ChatMessage message)
    {
        if (_clients.TryGetValue(targetCallsign, out var targetClient))
        {
            AddToHistory(message);
            var json = SerializeChatMessage(message);
            await SendLineAsync(targetClient, json);
        }
        // If not found, caller should handle the error
    }

    /// <inheritdoc />
    public IReadOnlyList<ChatMessage> GetRecentMessages(int count)
    {
        lock (_historyLock)
        {
            var take = Math.Min(count, _messageHistory.Count);
            return _messageHistory.Skip(_messageHistory.Count - take).Take(take).ToList().AsReadOnly();
        }
    }

    private async Task AcceptClientsAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var tcpClient = await _listener!.AcceptTcpClientAsync(ct);
                _ = HandleClientAsync(tcpClient, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                // Listener stopped
                break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken ct)
    {
        var client = new ConnectedClient(tcpClient);
        try
        {
            var stream = tcpClient.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

            // Wait for registration message (first message must be register)
            var registered = await WaitForRegistrationAsync(client, reader, ct);
            if (!registered)
            {
                tcpClient.Close();
                return;
            }

            // Process subsequent messages
            while (!ct.IsCancellationRequested && tcpClient.Connected)
            {
                string? line;
                try
                {
                    var readTask = reader.ReadLineAsync(ct).AsTask();
                    var timeoutTask = Task.Delay(TimeSpan.FromSeconds(ClientTimeoutSeconds), ct);
                    var completed = await Task.WhenAny(readTask, timeoutTask);

                    if (completed == timeoutTask)
                    {
                        // Client timed out
                        break;
                    }

                    line = await readTask;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException)
                {
                    break;
                }

                if (line == null)
                {
                    // Client disconnected (stream ended)
                    break;
                }

                client.LastActivityUtc = DateTime.UtcNow;
                await ProcessMessageAsync(client, line, ct);
            }
        }
        catch (Exception)
        {
            // Client error - treat as disconnect
        }
        finally
        {
            await RemoveClientAsync(client);
            tcpClient.Close();
        }
    }

    private async Task<bool> WaitForRegistrationAsync(ConnectedClient client, StreamReader reader, CancellationToken ct)
    {
        try
        {
            var readTask = reader.ReadLineAsync(ct).AsTask();
            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(ClientTimeoutSeconds), ct);
            var completed = await Task.WhenAny(readTask, timeoutTask);

            if (completed == timeoutTask)
            {
                return false;
            }

            var line = await readTask;
            if (line == null) return false;

            client.LastActivityUtc = DateTime.UtcNow;

            var msg = JsonSerializer.Deserialize<ProtocolMessage>(line, _jsonOptions);
            if (msg?.Type != "register")
            {
                await SendErrorAsync(client, "First message must be a register command.");
                return false;
            }

            return await HandleRegistrationAsync(client, msg);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<bool> HandleRegistrationAsync(ConnectedClient client, ProtocolMessage msg)
    {
        var callsign = msg.Callsign?.Trim() ?? string.Empty;
        var band = msg.Band?.Trim() ?? string.Empty;

        // Validate non-empty
        if (string.IsNullOrWhiteSpace(callsign) || string.IsNullOrWhiteSpace(band))
        {
            await SendErrorAsync(client, "Both callsign and band are required and must be non-empty.");
            return false;
        }

        // Validate lengths
        if (callsign.Length > MaxCallsignLength)
        {
            await SendErrorAsync(client, $"Callsign must be {MaxCallsignLength} characters or fewer.");
            return false;
        }

        if (band.Length > MaxBandLength)
        {
            await SendErrorAsync(client, $"Band must be {MaxBandLength} characters or fewer.");
            return false;
        }

        // Check for duplicate callsign
        if (_clients.ContainsKey(callsign))
        {
            await SendErrorAsync(client, "Callsign is already in use by another connected client.");
            return false;
        }

        // Register the client
        client.Registration = new ChatClientRegistration
        {
            Callsign = callsign,
            Band = band,
            ConnectedAtUtc = DateTime.UtcNow,
            RemoteEndpoint = client.TcpClient.Client.RemoteEndPoint?.ToString() ?? "unknown"
        };

        if (!_clients.TryAdd(callsign, client))
        {
            await SendErrorAsync(client, "Callsign is already in use by another connected client.");
            return false;
        }

        // Send ack
        var ack = new { type = "ack", action = "registered" };
        await SendLineAsync(client, JsonSerializer.Serialize(ack, _jsonOptions));

        // Notify other clients
        var joinNotification = new { type = "clientJoined", callsign, band };
        var json = JsonSerializer.Serialize(joinNotification, _jsonOptions);
        await BroadcastToOthersAsync(callsign, json);

        ClientConnected?.Invoke(this, new ChatClientEventArgs(client.Registration));
        return true;
    }

    private async Task ProcessMessageAsync(ConnectedClient client, string line, CancellationToken ct)
    {
        ProtocolMessage? msg;
        try
        {
            msg = JsonSerializer.Deserialize<ProtocolMessage>(line, _jsonOptions);
        }
        catch (JsonException)
        {
            await SendErrorAsync(client, "Invalid JSON message.");
            return;
        }

        if (msg == null)
        {
            await SendErrorAsync(client, "Empty message.");
            return;
        }

        switch (msg.Type)
        {
            case "message":
                await HandleBroadcastMessageAsync(client, msg);
                break;
            case "private":
                await HandlePrivateMessageAsync(client, msg);
                break;
            case "bandUpdate":
                await HandleBandUpdateAsync(client, msg);
                break;
            case "disconnect":
                // Graceful disconnect - will be handled by the finally block in HandleClientAsync
                client.TcpClient.Close();
                break;
            default:
                await SendErrorAsync(client, $"Unknown message type: {msg.Type}");
                break;
        }
    }

    private async Task HandleBroadcastMessageAsync(ConnectedClient client, ProtocolMessage msg)
    {
        if (string.IsNullOrEmpty(msg.Content))
        {
            await SendErrorAsync(client, "Message content cannot be empty.");
            return;
        }

        var chatMessage = new ChatMessage
        {
            SenderCallsign = client.Registration!.Callsign,
            SenderBand = client.Registration.Band,
            TimestampUtc = DateTime.UtcNow,
            Content = msg.Content,
            TargetCallsign = null
        };

        AddToHistory(chatMessage);

        var json = SerializeChatMessage(chatMessage);
        await BroadcastToAllAsync(json);
    }

    private async Task HandlePrivateMessageAsync(ConnectedClient client, ProtocolMessage msg)
    {
        if (string.IsNullOrEmpty(msg.Content))
        {
            await SendErrorAsync(client, "Message content cannot be empty.");
            return;
        }

        if (string.IsNullOrWhiteSpace(msg.Target))
        {
            await SendErrorAsync(client, "Target callsign is required for private messages.");
            return;
        }

        if (!_clients.TryGetValue(msg.Target, out var targetClient))
        {
            await SendErrorAsync(client, $"Target callsign '{msg.Target}' is not connected.");
            return;
        }

        var chatMessage = new ChatMessage
        {
            SenderCallsign = client.Registration!.Callsign,
            SenderBand = client.Registration.Band,
            TimestampUtc = DateTime.UtcNow,
            Content = msg.Content,
            TargetCallsign = msg.Target
        };

        AddToHistory(chatMessage);

        var json = SerializeChatMessage(chatMessage);
        // Send to target only
        await SendLineAsync(targetClient, json);
        // Also send confirmation back to sender
        await SendLineAsync(client, json);
    }

    private async Task HandleBandUpdateAsync(ConnectedClient client, ProtocolMessage msg)
    {
        var newBand = msg.Band?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(newBand))
        {
            await SendErrorAsync(client, "Band cannot be empty.");
            return;
        }

        if (newBand.Length > MaxBandLength)
        {
            await SendErrorAsync(client, $"Band must be {MaxBandLength} characters or fewer.");
            return;
        }

        client.Registration!.Band = newBand;

        var notification = new { type = "bandChanged", callsign = client.Registration.Callsign, band = newBand };
        var json = JsonSerializer.Serialize(notification, _jsonOptions);
        await BroadcastToAllAsync(json);
    }

    private async Task RemoveClientAsync(ConnectedClient client)
    {
        if (client.Registration == null) return;

        var callsign = client.Registration.Callsign;
        if (_clients.TryRemove(callsign, out _))
        {
            // Notify other clients
            var leftNotification = new { type = "clientLeft", callsign };
            var json = JsonSerializer.Serialize(leftNotification, _jsonOptions);
            await BroadcastToAllAsync(json);

            ClientDisconnected?.Invoke(this, new ChatClientEventArgs(client.Registration));
        }
    }

    private async Task DisconnectClientAsync(ConnectedClient client, bool notify)
    {
        try
        {
            client.TcpClient.Close();
        }
        catch
        {
            // Ignore close errors during shutdown
        }
    }

    private async Task BroadcastToAllAsync(string json)
    {
        var tasks = new List<Task>();
        foreach (var kvp in _clients)
        {
            tasks.Add(SendLineAsync(kvp.Value, json));
        }
        await Task.WhenAll(tasks);
    }

    private async Task BroadcastToOthersAsync(string excludeCallsign, string json)
    {
        var tasks = new List<Task>();
        foreach (var kvp in _clients)
        {
            if (!string.Equals(kvp.Key, excludeCallsign, StringComparison.OrdinalIgnoreCase))
            {
                tasks.Add(SendLineAsync(kvp.Value, json));
            }
        }
        await Task.WhenAll(tasks);
    }

    private async Task SendLineAsync(ConnectedClient client, string json)
    {
        try
        {
            if (!client.TcpClient.Connected) return;

            var data = Encoding.UTF8.GetBytes(json + "\n");
            await client.WriteSemaphore.WaitAsync();
            try
            {
                var stream = client.TcpClient.GetStream();
                await stream.WriteAsync(data);
                await stream.FlushAsync();
            }
            finally
            {
                client.WriteSemaphore.Release();
            }
        }
        catch (Exception)
        {
            // Client may have disconnected during send - will be cleaned up by timeout or read failure
        }
    }

    private async Task SendErrorAsync(ConnectedClient client, string message)
    {
        var error = new { type = "error", message };
        await SendLineAsync(client, JsonSerializer.Serialize(error, _jsonOptions));
    }

    private void AddToHistory(ChatMessage message)
    {
        lock (_historyLock)
        {
            _messageHistory.Add(message);
            while (_messageHistory.Count > MaxHistorySize)
            {
                _messageHistory.RemoveAt(0);
            }
        }
    }

    private string SerializeChatMessage(ChatMessage message)
    {
        var obj = new
        {
            type = "chat",
            sender = message.SenderCallsign,
            band = message.SenderBand,
            timestamp = message.TimestampUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            content = message.Content,
            isPrivate = message.IsPrivate,
            target = message.TargetCallsign
        };
        return JsonSerializer.Serialize(obj, _jsonOptions);
    }

    private void CheckClientTimeouts(object? state)
    {
        var now = DateTime.UtcNow;
        var timeout = TimeSpan.FromSeconds(ClientTimeoutSeconds);

        foreach (var kvp in _clients)
        {
            if (now - kvp.Value.LastActivityUtc > timeout)
            {
                // Close the client connection - the HandleClientAsync loop will clean up
                try
                {
                    kvp.Value.TcpClient.Close();
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _timeoutTimer?.Dispose();
        _cts?.Cancel();
        _listener?.Stop();

        foreach (var kvp in _clients)
        {
            try { kvp.Value.TcpClient.Close(); } catch { }
            kvp.Value.WriteSemaphore.Dispose();
        }
        _clients.Clear();

        _cts?.Dispose();
    }

    /// <summary>
    /// Internal representation of a connected client with its TCP connection and metadata.
    /// </summary>
    private sealed class ConnectedClient
    {
        public TcpClient TcpClient { get; }
        public ChatClientRegistration? Registration { get; set; }
        public DateTime LastActivityUtc { get; set; } = DateTime.UtcNow;
        public SemaphoreSlim WriteSemaphore { get; } = new(1, 1);

        public ConnectedClient(TcpClient tcpClient)
        {
            TcpClient = tcpClient;
        }
    }

    /// <summary>
    /// Protocol message DTO for JSON deserialization of incoming client messages.
    /// </summary>
    private sealed class ProtocolMessage
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("callsign")]
        public string? Callsign { get; set; }

        [JsonPropertyName("band")]
        public string? Band { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("target")]
        public string? Target { get; set; }
    }
}
