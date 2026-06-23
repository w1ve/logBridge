using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;

namespace LogBridge.Core.Services;

/// <summary>
/// Broadcasts the web chat URL at regular intervals via UDP.
/// Desktop chat clients listen for these broadcasts to auto-discover the web chat address.
/// </summary>
public class UdpUrlBroadcaster : IDisposable
{
    private UdpClient? _udpClient;
    private Task? _broadcastTask;
    private CancellationTokenSource? _cts;
    private bool _disposed;
    private readonly IBridgeLogger? _logger;

    public UdpUrlBroadcaster(IBridgeLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Starts broadcasting the URL on the specified port at the given interval.
    /// </summary>
    /// <param name="url">The web chat URL to broadcast (e.g., "http://192.168.1.5:8080")</param>
    /// <param name="port">UDP port to broadcast on</param>
    /// <param name="intervalSeconds">Interval between broadcasts in seconds</param>
    /// <param name="ct">Cancellation token to stop broadcasting</param>
    public Task StartAsync(string url, int port, int intervalSeconds, CancellationToken ct)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(UdpUrlBroadcaster));

        try
        {
            _udpClient = new UdpClient();
            _udpClient.EnableBroadcast = true;
        }
        catch (SocketException ex)
        {
            _logger?.LogWarning(
                $"UDP broadcast socket creation failed (port conflict or permissions): {ex.Message}",
                context: "UdpUrlBroadcaster");
            _udpClient?.Dispose();
            _udpClient = null;
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _broadcastTask = BroadcastLoopAsync(url, port, intervalSeconds, _cts.Token);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the broadcast loop.
    /// </summary>
    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync();

            if (_broadcastTask is not null)
            {
                try
                {
                    await _broadcastTask.WaitAsync(TimeSpan.FromSeconds(1));
                }
                catch (TimeoutException)
                {
                    // Loop did not stop in time — continue with cleanup
                }
                catch (OperationCanceledException)
                {
                    // Expected when cancellation is signalled
                }
            }
        }

        CleanupResources();
    }

    private async Task BroadcastLoopAsync(string url, int port, int intervalSeconds, CancellationToken ct)
    {
        var endpoint = new IPEndPoint(IPAddress.Broadcast, port);
        var webServerPort = ExtractPort(url);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var message = new WebChatDiscoveryMessage
                {
                    Url = url,
                    Port = webServerPort,
                    Timestamp = DateTime.UtcNow.ToString("o")
                };

                var json = JsonSerializer.Serialize(message);
                var bytes = Encoding.UTF8.GetBytes(json);

                if (_udpClient is not null)
                {
                    await _udpClient.SendAsync(bytes, bytes.Length, endpoint);
                }
            }
            catch (SocketException)
            {
                // Network unavailable or send error — skip this cycle and continue
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), ct);
            }
            catch (OperationCanceledException)
            {
                // Cancellation requested — exit the loop
                break;
            }
        }
    }

    private static int ExtractPort(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.Port;
        }
        return 0;
    }

    private void CleanupResources()
    {
        _udpClient?.Dispose();
        _udpClient = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _cts?.Cancel();
        CleanupResources();

        GC.SuppressFinalize(this);
    }
}
