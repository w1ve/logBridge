using System.ComponentModel;
using System.Net.Sockets;
using System.Text;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using Microsoft.Extensions.Logging;

namespace LogBridge.Core.Services;

/// <summary>
/// TCP adapter for communicating with the N3FJP Hub.
/// Manages connection lifecycle, keep-alive, auto-reconnect, and log synchronization.
/// </summary>
public class N3FjpTcpAdapter : IN3FjpTcpAdapter
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultReconnectInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(30);
    private static readonly Encoding ProtocolEncoding = Encoding.UTF8;

    private readonly IQsoSerializer _serializer;
    private readonly ILogger<N3FjpTcpAdapter>? _logger;
    private readonly bool _isDesignMode;

    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private CancellationTokenSource? _readCts;
    private CancellationTokenSource? _keepAliveCts;
    private CancellationTokenSource? _reconnectCts;
    private Task? _readTask;
    private Task? _keepAliveTask;
    private Task? _reconnectTask;

    private ConnectionState _state = ConnectionState.Disconnected;
    private string _host = string.Empty;
    private int _port;
    private TimeSpan _reconnectInterval = DefaultReconnectInterval;
    private string _endpoint = string.Empty;
    private bool _disposed;
    private bool _disconnectRequested;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <inheritdoc />
    public ConnectionState State
    {
        get => _state;
        private set
        {
            ConnectionState previous;
            lock (_stateLock)
            {
                if (_state == value) return;
                previous = _state;
                _state = value;
            }
            OnStateChanged(previous, value);
        }
    }

    /// <inheritdoc />
    public event EventHandler<ConnectionStateChangedEventArgs>? StateChanged;

    /// <summary>
    /// Raised when a complete message is received from the N3FJP Hub.
    /// </summary>
    public event EventHandler<string>? MessageReceived;

    /// <summary>
    /// Creates a new N3FjpTcpAdapter.
    /// </summary>
    /// <param name="serializer">QSO serializer for parsing hub responses.</param>
    /// <param name="logger">Optional logger instance.</param>
    /// <param name="isDesignMode">When true, suppresses all socket operations (for VS Designer compatibility).</param>
    public N3FjpTcpAdapter(IQsoSerializer serializer, ILogger<N3FjpTcpAdapter>? logger = null, bool isDesignMode = false)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _logger = logger;
        _isDesignMode = isDesignMode;
    }

    /// <summary>
    /// Gets or sets the reconnect interval. Default is 5 seconds.
    /// </summary>
    public TimeSpan ReconnectInterval
    {
        get => _reconnectInterval;
        set => _reconnectInterval = value > TimeSpan.Zero ? value : DefaultReconnectInterval;
    }

    /// <inheritdoc />
    public async Task ConnectAsync(string host, int port, CancellationToken ct)
    {
        if (_isDesignMode) return;

        ObjectDisposedException.ThrowIf(_disposed, this);

        _host = host;
        _port = port;
        _endpoint = $"{host}:{port}";
        _disconnectRequested = false;

        await ConnectInternalAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DisconnectAsync()
    {
        if (_isDesignMode) return;

        ObjectDisposedException.ThrowIf(_disposed, this);

        _disconnectRequested = true;

        // Stop reconnect attempts
        StopReconnectTimer();

        // Send disconnect command before closing
        if (State == ConnectionState.Connected && _stream != null)
        {
            try
            {
                var disconnectCmd = "<command:DISCONNECT>";
                await SendRawAsync(disconnectCmd, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogDebug(ex, "Failed to send disconnect command to {Endpoint}", _endpoint);
            }
        }

        // Clean up connection resources
        CleanupConnection();
        State = ConnectionState.Disconnected;
    }

    /// <inheritdoc />
    public async Task SendCommandAsync(string command, CancellationToken ct)
    {
        if (_isDesignMode) return;

        ObjectDisposedException.ThrowIf(_disposed, this);

        if (State != ConnectionState.Connected)
        {
            throw new InvalidOperationException(
                $"Cannot send command while in state '{State}'. Must be Connected.");
        }

        await SendRawAsync(command, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<QsoRecord>> SynchronizeLogAsync(CancellationToken ct)
    {
        if (_isDesignMode) return Array.Empty<QsoRecord>();

        ObjectDisposedException.ThrowIf(_disposed, this);

        if (State != ConnectionState.Connected)
        {
            throw new InvalidOperationException(
                $"Cannot synchronize log while in state '{State}'. Must be Connected.");
        }

        var records = new List<QsoRecord>();

        try
        {
            _logger?.LogInformation("Starting log synchronization from {Endpoint}", _endpoint);

            // Request the current log from the N3FJP Hub
            await SendRawAsync("<command:READLOG>", ct).ConfigureAwait(false);

            // Read responses until we get an end-of-log marker or timeout
            var syncTimeout = TimeSpan.FromSeconds(30);
            using var syncCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            syncCts.CancelAfter(syncTimeout);

            var buffer = new StringBuilder();
            var readBuffer = new byte[4096];

            while (!syncCts.Token.IsCancellationRequested)
            {
                if (_stream == null || !_stream.CanRead) break;

                int bytesRead;
                try
                {
                    bytesRead = await _stream.ReadAsync(readBuffer, syncCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (bytesRead == 0) break;

                var chunk = ProtocolEncoding.GetString(readBuffer, 0, bytesRead);
                buffer.Append(chunk);

                // Process complete messages (delimited by newline)
                var content = buffer.ToString();
                var lines = content.Split('\n');

                // Process all complete lines (last element may be incomplete)
                for (int i = 0; i < lines.Length - 1; i++)
                {
                    var line = lines[i].TrimEnd('\r');
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    // End-of-log marker
                    if (line.Contains("<N3FJPEvent:ENDOFLOG>", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("<command:ENDOFLOG>", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger?.LogInformation("Log synchronization complete. {Count} QSOs loaded from {Endpoint}",
                            records.Count, _endpoint);
                        return records;
                    }

                    // Try to parse as a QSO record
                    var parseResult = _serializer.ParseN3FjpCommand(line);
                    if (parseResult.IsSuccess && parseResult.Value != null)
                    {
                        records.Add(parseResult.Value);
                    }
                    else
                    {
                        _logger?.LogDebug("Skipped non-QSO line during sync: {Line}", Truncate(line, 200));
                    }
                }

                // Keep the incomplete last portion in the buffer
                buffer.Clear();
                buffer.Append(lines[^1]);
            }

            _logger?.LogInformation("Log synchronization completed (timeout/end). {Count} QSOs loaded from {Endpoint}",
                records.Count, _endpoint);
        }
        catch (OperationCanceledException)
        {
            _logger?.LogWarning("Log synchronization cancelled for {Endpoint}. {Count} QSOs loaded before cancellation.",
                _endpoint, records.Count);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error during log synchronization from {Endpoint}. {Count} QSOs loaded before error.",
                _endpoint, records.Count);
        }

        return records;
    }

    /// <summary>
    /// Releases all resources used by the adapter.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;

        if (disposing)
        {
            _disconnectRequested = true;
            StopReconnectTimer();
            StopKeepAlive();
            StopReading();
            CleanupConnection();
            _sendLock.Dispose();
        }
    }

    private async Task ConnectInternalAsync(CancellationToken ct)
    {
        State = ConnectionState.Connecting;

        try
        {
            _tcpClient = new TcpClient();

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(ConnectTimeout);

            _logger?.LogInformation("Connecting to N3FJP Hub at {Endpoint}", _endpoint);

            await _tcpClient.ConnectAsync(_host, _port, connectCts.Token).ConfigureAwait(false);

            _stream = _tcpClient.GetStream();
            State = ConnectionState.Connected;

            _logger?.LogInformation("Connected to N3FJP Hub at {Endpoint}", _endpoint);

            // Start background read loop and keep-alive
            StartReading();
            StartKeepAlive();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Connect timeout
            _logger?.LogWarning("Connection to N3FJP Hub at {Endpoint} timed out after {Timeout}s",
                _endpoint, ConnectTimeout.TotalSeconds);
            CleanupConnection();
            State = ConnectionState.Error;
            StartReconnectTimer();
        }
        catch (SocketException ex)
        {
            _logger?.LogWarning(ex, "Connection to N3FJP Hub at {Endpoint} failed: {Message}",
                _endpoint, ex.Message);
            CleanupConnection();
            State = ConnectionState.Error;
            StartReconnectTimer();
        }
        catch (OperationCanceledException)
        {
            // Caller cancelled
            CleanupConnection();
            State = ConnectionState.Disconnected;
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Unexpected error connecting to N3FJP Hub at {Endpoint}", _endpoint);
            CleanupConnection();
            State = ConnectionState.Error;
            StartReconnectTimer();
        }
    }

    private void StartReading()
    {
        _readCts = new CancellationTokenSource();
        _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token));
    }

    private void StopReading()
    {
        _readCts?.Cancel();
        _readCts?.Dispose();
        _readCts = null;
        _readTask = null;
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[4096];
        var messageBuffer = new StringBuilder();

        try
        {
            while (!ct.IsCancellationRequested && _stream != null && _stream.CanRead)
            {
                int bytesRead;
                try
                {
                    bytesRead = await _stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException)
                {
                    // Connection lost
                    break;
                }

                if (bytesRead == 0)
                {
                    // Remote closed the connection
                    break;
                }

                var chunk = ProtocolEncoding.GetString(buffer, 0, bytesRead);
                messageBuffer.Append(chunk);

                // Process complete messages (newline-delimited)
                var content = messageBuffer.ToString();
                var lines = content.Split('\n');

                for (int i = 0; i < lines.Length - 1; i++)
                {
                    var line = lines[i].TrimEnd('\r');
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        _logger?.LogDebug("Received from {Endpoint}: {Message}", _endpoint, Truncate(line, 200));
                        MessageReceived?.Invoke(this, line);
                    }
                }

                // Keep the incomplete last portion
                messageBuffer.Clear();
                messageBuffer.Append(lines[^1]);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger?.LogDebug(ex, "Read loop exception for {Endpoint}", _endpoint);
        }

        // If we exited the read loop and we didn't request disconnect, it means connection was lost
        if (!ct.IsCancellationRequested && !_disconnectRequested)
        {
            _logger?.LogWarning("Connection to N3FJP Hub at {Endpoint} lost", _endpoint);
            CleanupConnection();
            State = ConnectionState.Disconnected;
            StartReconnectTimer();
        }
    }

    private void StartKeepAlive()
    {
        _keepAliveCts = new CancellationTokenSource();
        _keepAliveTask = Task.Run(() => KeepAliveLoopAsync(_keepAliveCts.Token));
    }

    private void StopKeepAlive()
    {
        _keepAliveCts?.Cancel();
        _keepAliveCts?.Dispose();
        _keepAliveCts = null;
        _keepAliveTask = null;
    }

    private async Task KeepAliveLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(KeepAliveInterval, ct).ConfigureAwait(false);

                if (State == ConnectionState.Connected && _stream != null)
                {
                    try
                    {
                        // N3FJP keep-alive: query QSO count (valid command that gets a response)
                        await SendRawAsync("<CMD><QSOCOUNT></CMD>", ct).ConfigureAwait(false);
                        _logger?.LogDebug("Keep-alive sent to {Endpoint}", _endpoint);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        _logger?.LogDebug(ex, "Keep-alive send failed for {Endpoint}", _endpoint);
                        // Connection will be detected as lost by read loop
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown
        }
    }

    private void StartReconnectTimer()
    {
        if (_disconnectRequested || _disposed) return;

        StopReconnectTimer();
        _reconnectCts = new CancellationTokenSource();
        _reconnectTask = Task.Run(() => ReconnectLoopAsync(_reconnectCts.Token));
    }

    private void StopReconnectTimer()
    {
        _reconnectCts?.Cancel();
        _reconnectCts?.Dispose();
        _reconnectCts = null;
        _reconnectTask = null;
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && !_disconnectRequested && !_disposed)
            {
                _logger?.LogDebug("Reconnect to {Endpoint} scheduled in {Interval}s",
                    _endpoint, _reconnectInterval.TotalSeconds);

                await Task.Delay(_reconnectInterval, ct).ConfigureAwait(false);

                if (ct.IsCancellationRequested || _disconnectRequested || _disposed) break;

                _logger?.LogInformation("Attempting reconnect to N3FJP Hub at {Endpoint}", _endpoint);

                await ConnectInternalAsync(ct).ConfigureAwait(false);

                // If connected, stop the loop
                if (State == ConnectionState.Connected)
                {
                    _logger?.LogInformation("Reconnected to N3FJP Hub at {Endpoint}", _endpoint);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown
        }
    }

    private async Task SendRawAsync(string message, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream == null || !_stream.CanWrite)
            {
                throw new ObjectDisposedException("Stream is not available for writing.");
            }

            var data = ProtocolEncoding.GetBytes(message + "\r\n");

            // Diagnostic: dump what we're sending to N3FJP
            var diagPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n3fjp_send_diag.txt");
            File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] SENDING ({data.Length} bytes): {message}\n");

            await _stream.WriteAsync(data, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void CleanupConnection()
    {
        StopKeepAlive();
        StopReading();

        try
        {
            _stream?.Close();
            _stream?.Dispose();
        }
        catch { /* best-effort cleanup */ }

        try
        {
            _tcpClient?.Close();
            _tcpClient?.Dispose();
        }
        catch { /* best-effort cleanup */ }

        _stream = null;
        _tcpClient = null;
    }

    private void OnStateChanged(ConnectionState previous, ConnectionState newState)
    {
        _logger?.LogInformation("N3FJP connection state changed: {Previous} → {New} ({Endpoint})",
            previous, newState, _endpoint);

        StateChanged?.Invoke(this, new ConnectionStateChangedEventArgs(previous, newState, _endpoint));
    }

    private static string Truncate(string input, int maxLength)
    {
        if (input.Length <= maxLength) return input;
        return input[..maxLength] + "...[truncated]";
    }
}
