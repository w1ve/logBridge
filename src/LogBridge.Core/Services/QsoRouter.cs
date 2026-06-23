using System.Collections.Concurrent;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using Microsoft.Extensions.Logging;

namespace LogBridge.Core.Services;

/// <summary>
/// Routes QSO records between N3FJP and N1MM+ systems with echo-loop prevention,
/// duplicate detection, outbound queueing, and correction/deletion handling.
/// </summary>
public class QsoRouter : IQsoRouter
{
    private const int MaxQueueSize = 1000;
    private const string BridgeOriginTag = "LogBridge";

    private readonly IN3FjpTcpAdapter _n3FjpAdapter;
    private readonly IN1MmUdpAdapter _n1MmAdapter;
    private readonly IDuplicateIndex _duplicateIndex;
    private readonly IQsoSerializer _serializer;
    private readonly BridgeConfiguration _configuration;
    private readonly ILogger<QsoRouter>? _logger;

    private readonly ConcurrentQueue<string> _outboundN3FjpQueue = new();
    private volatile int _outboundQueueCount;
    private readonly object _queueLock = new();

    private CancellationTokenSource? _cts;
    private volatile bool _isRunning;

    private int _totalRoutedCount;
    private int _duplicatesDetectedCount;
    private int _errorCount;

    public int TotalRoutedCount => _totalRoutedCount;
    public int DuplicatesDetectedCount => _duplicatesDetectedCount;
    public int ErrorCount => _errorCount;

    public event EventHandler<QsoRoutedEventArgs>? QsoRouted;
    public event EventHandler<QsoDiscardedEventArgs>? QsoDiscarded;

    public QsoRouter(
        IN3FjpTcpAdapter n3FjpAdapter,
        IN1MmUdpAdapter n1MmAdapter,
        IDuplicateIndex duplicateIndex,
        IQsoSerializer serializer,
        BridgeConfiguration configuration,
        ILogger<QsoRouter>? logger = null)
    {
        _n3FjpAdapter = n3FjpAdapter ?? throw new ArgumentNullException(nameof(n3FjpAdapter));
        _n1MmAdapter = n1MmAdapter ?? throw new ArgumentNullException(nameof(n1MmAdapter));
        _duplicateIndex = duplicateIndex ?? throw new ArgumentNullException(nameof(duplicateIndex));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken ct)
    {
        if (_isRunning) return Task.CompletedTask;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _isRunning = true;

        // Subscribe to N3FJP adapter state changes for queue replay
        _n3FjpAdapter.StateChanged += OnN3FjpStateChanged;

        _logger?.LogInformation("QsoRouter started.");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync()
    {
        if (!_isRunning) return Task.CompletedTask;

        _isRunning = false;
        _n3FjpAdapter.StateChanged -= OnN3FjpStateChanged;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        _logger?.LogInformation("QsoRouter stopped.");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Handles an incoming QSO from N3FJP (new contact).
    /// Routes to N1MM+ via UDP broadcast.
    /// </summary>
    public async Task HandleN3FjpQsoAsync(QsoRecord record)
    {
        if (!_isRunning) return;

        try
        {
            _logger?.LogInformation(
                "[ROUTER] HandleN3FjpQsoAsync: {Callsign} Band={Band} Mode={Mode}, BridgeOriginId={OriginId}",
                record.Callsign, record.Band, record.Mode, record.BridgeOriginId ?? "(null)");

            // Echo-loop detection: discard if Bridge-originated
            if (!string.IsNullOrEmpty(record.BridgeOriginId))
            {
                DiscardRecord(record, "Echo-loop detected: QSO has BridgeOriginId (Bridge-originated).");
                return;
            }

            // Duplicate detection
            if (_duplicateIndex.IsDuplicate(record.Callsign, record.Band, record.Mode))
            {
                Interlocked.Increment(ref _duplicatesDetectedCount);
                _logger?.LogInformation(
                    "[ROUTER] N3FJP DUPLICATE: {Callsign} Band={Band} Mode={Mode} already in index (count={Count})",
                    record.Callsign, record.Band, record.Mode, _duplicateIndex.Count);
                DiscardRecord(record, $"Duplicate detected: {record.Callsign} on {record.Band}/{record.Mode}.");
                return;
            }

            // Mark as Bridge-originated before forwarding
            record.BridgeOriginId = BridgeOriginTag;

            // Add to duplicate index BEFORE sending (prevents echo-loop during TCP delay)
            var key = new DuplicateKey(record.Callsign, record.Band, record.Mode);
            _duplicateIndex.Add(key, record);

            // Send to N1MM+ via TCP on port 52001 (JTDX/Others TCP interface)
            var ct = _cts?.Token ?? CancellationToken.None;
            await SendToN1MmViaTcpAsync(record, ct).ConfigureAwait(false);

            // Emit routed event
            Interlocked.Increment(ref _totalRoutedCount);
            OnQsoRouted(record, RoutingDirection.N3FjpToN1Mm);

            _logger?.LogInformation(
                "Routed QSO N3FJP→N1MM+: {Callsign} {Band} {Mode}",
                record.Callsign, record.Band, record.Mode);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(ex, "Error routing N3FJP→N1MM+ QSO: {Callsign}", record.Callsign);
        }
    }

    /// <summary>
    /// Handles an incoming QSO from N1MM+ (new contact).
    /// Routes to N3FJP via TCP command.
    /// </summary>
    public async Task HandleN1MmQsoAsync(QsoRecord record)
    {
        if (!_isRunning)
        {
            _logger?.LogWarning("HandleN1MmQsoAsync called but router is not running");
            return;
        }

        try
        {
            _logger?.LogInformation(
                "[ROUTER] HandleN1MmQsoAsync: {Callsign} {Band} {Mode}, BridgeOriginId={OriginId}",
                record.Callsign, record.Band, record.Mode, record.BridgeOriginId ?? "(null)");

            // Echo-loop detection: discard if Bridge-originated
            if (!string.IsNullOrEmpty(record.BridgeOriginId))
            {
                DiscardRecord(record, "Echo-loop detected: QSO has BridgeOriginId (Bridge-originated).");
                return;
            }

            // Duplicate detection
            if (_duplicateIndex.IsDuplicate(record.Callsign, record.Band, record.Mode))
            {
                Interlocked.Increment(ref _duplicatesDetectedCount);
                _logger?.LogInformation(
                    "[ROUTER] DUPLICATE: {Callsign} {Band} {Mode} already in index",
                    record.Callsign, record.Band, record.Mode);
                DiscardRecord(record, $"Duplicate detected: {record.Callsign} on {record.Band}/{record.Mode}.");
                return;
            }

            // Mark as Bridge-originated before forwarding
            record.BridgeOriginId = BridgeOriginTag;

            // Serialize to N3FJP command
            var command = _serializer.SerializeToN3FjpCommand(record, N3FjpCommandType.AddQso);
            _logger?.LogInformation(
                "[ROUTER] Serialized N3FJP command ({Length} chars), N3FJP state={State}",
                command.Length, _n3FjpAdapter.State);

            // Send to N3FJP (or queue if unavailable)
            await SendOrQueueN3FjpCommandAsync(command).ConfigureAwait(false);

            // Add to duplicate index
            var key = new DuplicateKey(record.Callsign, record.Band, record.Mode);
            _duplicateIndex.Add(key, record);

            // Emit routed event
            Interlocked.Increment(ref _totalRoutedCount);
            OnQsoRouted(record, RoutingDirection.N1MmToN3Fjp);

            _logger?.LogInformation(
                "Routed QSO N1MM+→N3FJP: {Callsign} {Band} {Mode}",
                record.Callsign, record.Band, record.Mode);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(ex, "Error routing N1MM+→N3FJP QSO: {Callsign}", record.Callsign);
        }
    }

    /// <summary>
    /// Handles a correction (ContactReplace) from N3FJP.
    /// Forwards update to N1MM+ and updates the duplicate index.
    /// </summary>
    public async Task HandleN3FjpCorrectionAsync(QsoRecord correctedRecord)
    {
        if (!_isRunning) return;

        try
        {
            // Echo-loop detection
            if (!string.IsNullOrEmpty(correctedRecord.BridgeOriginId))
            {
                DiscardRecord(correctedRecord, "Echo-loop detected on correction: BridgeOriginId present.");
                return;
            }

            // Match to existing entry in index
            var key = new DuplicateKey(correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode);
            if (!_duplicateIndex.IsDuplicate(correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode))
            {
                _logger?.LogWarning(
                    "Unmatched correction from N3FJP: {Callsign} {Band} {Mode} {Timestamp}",
                    correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode, correctedRecord.TimestampUtc);
                return;
            }

            // Mark as Bridge-originated
            correctedRecord.BridgeOriginId = BridgeOriginTag;

            // Serialize and forward to N1MM+ as ContactReplace
            var xml = _serializer.SerializeToN1MmXml(correctedRecord, N1MmMessageType.ContactReplace, _configuration);
            var ct = _cts?.Token ?? CancellationToken.None;
            await _n1MmAdapter.BroadcastAsync(xml, ct).ConfigureAwait(false);

            // Update duplicate index with corrected data
            var newKey = new DuplicateKey(correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode);
            _duplicateIndex.TryUpdate(key, newKey, correctedRecord);

            Interlocked.Increment(ref _totalRoutedCount);
            OnQsoRouted(correctedRecord, RoutingDirection.N3FjpToN1Mm);

            _logger?.LogInformation(
                "Routed correction N3FJP→N1MM+: {Callsign} {Band} {Mode}",
                correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(ex, "Error routing N3FJP correction: {Callsign}", correctedRecord.Callsign);
        }
    }

    /// <summary>
    /// Handles a correction (ContactReplace) from N1MM+.
    /// Forwards update to N3FJP and updates the duplicate index.
    /// </summary>
    public async Task HandleN1MmCorrectionAsync(QsoRecord correctedRecord)
    {
        if (!_isRunning) return;

        try
        {
            // Echo-loop detection
            if (!string.IsNullOrEmpty(correctedRecord.BridgeOriginId))
            {
                DiscardRecord(correctedRecord, "Echo-loop detected on correction: BridgeOriginId present.");
                return;
            }

            // Match to existing entry in index
            var key = new DuplicateKey(correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode);
            if (!_duplicateIndex.IsDuplicate(correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode))
            {
                _logger?.LogWarning(
                    "Unmatched correction from N1MM+: {Callsign} {Band} {Mode} {Timestamp}",
                    correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode, correctedRecord.TimestampUtc);
                return;
            }

            // Mark as Bridge-originated
            correctedRecord.BridgeOriginId = BridgeOriginTag;

            // Serialize and forward to N3FJP as Update command
            var command = _serializer.SerializeToN3FjpCommand(correctedRecord, N3FjpCommandType.Update);
            await SendOrQueueN3FjpCommandAsync(command).ConfigureAwait(false);

            // Update duplicate index with corrected data
            var newKey = new DuplicateKey(correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode);
            _duplicateIndex.TryUpdate(key, newKey, correctedRecord);

            Interlocked.Increment(ref _totalRoutedCount);
            OnQsoRouted(correctedRecord, RoutingDirection.N1MmToN3Fjp);

            _logger?.LogInformation(
                "Routed correction N1MM+→N3FJP: {Callsign} {Band} {Mode}",
                correctedRecord.Callsign, correctedRecord.Band, correctedRecord.Mode);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(ex, "Error routing N1MM+ correction: {Callsign}", correctedRecord.Callsign);
        }
    }

    /// <summary>
    /// Handles a deletion (ContactDelete) from N3FJP.
    /// Forwards delete to N1MM+ and removes from the duplicate index.
    /// </summary>
    public async Task HandleN3FjpDeletionAsync(QsoRecord deletedRecord)
    {
        if (!_isRunning) return;

        try
        {
            // Echo-loop detection
            if (!string.IsNullOrEmpty(deletedRecord.BridgeOriginId))
            {
                DiscardRecord(deletedRecord, "Echo-loop detected on deletion: BridgeOriginId present.");
                return;
            }

            var key = new DuplicateKey(deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode);

            // Check if entry exists in index
            if (!_duplicateIndex.IsDuplicate(deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode))
            {
                _logger?.LogWarning(
                    "Unmatched deletion from N3FJP: {Callsign} {Band} {Mode}",
                    deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode);
            }

            // Mark as Bridge-originated
            deletedRecord.BridgeOriginId = BridgeOriginTag;

            // Serialize and forward to N1MM+ as ContactDelete
            var xml = _serializer.SerializeToN1MmXml(deletedRecord, N1MmMessageType.ContactDelete, _configuration);
            var ct = _cts?.Token ?? CancellationToken.None;
            await _n1MmAdapter.BroadcastAsync(xml, ct).ConfigureAwait(false);

            // Remove from duplicate index
            _duplicateIndex.Remove(key);

            Interlocked.Increment(ref _totalRoutedCount);
            OnQsoRouted(deletedRecord, RoutingDirection.N3FjpToN1Mm);

            _logger?.LogInformation(
                "Routed deletion N3FJP→N1MM+: {Callsign} {Band} {Mode}",
                deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(ex, "Error routing N3FJP deletion: {Callsign}", deletedRecord.Callsign);
        }
    }

    /// <summary>
    /// Handles a deletion (ContactDelete) from N1MM+.
    /// Forwards delete to N3FJP and removes from the duplicate index.
    /// </summary>
    public async Task HandleN1MmDeletionAsync(QsoRecord deletedRecord)
    {
        if (!_isRunning) return;

        try
        {
            // Echo-loop detection
            if (!string.IsNullOrEmpty(deletedRecord.BridgeOriginId))
            {
                DiscardRecord(deletedRecord, "Echo-loop detected on deletion: BridgeOriginId present.");
                return;
            }

            var key = new DuplicateKey(deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode);

            // Check if entry exists in index
            if (!_duplicateIndex.IsDuplicate(deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode))
            {
                _logger?.LogWarning(
                    "Unmatched deletion from N1MM+: {Callsign} {Band} {Mode}",
                    deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode);
            }

            // Mark as Bridge-originated
            deletedRecord.BridgeOriginId = BridgeOriginTag;

            // Serialize and forward to N3FJP as Delete command
            var command = _serializer.SerializeToN3FjpCommand(deletedRecord, N3FjpCommandType.Delete);
            await SendOrQueueN3FjpCommandAsync(command).ConfigureAwait(false);

            // Remove from duplicate index
            _duplicateIndex.Remove(key);

            Interlocked.Increment(ref _totalRoutedCount);
            OnQsoRouted(deletedRecord, RoutingDirection.N1MmToN3Fjp);

            _logger?.LogInformation(
                "Routed deletion N1MM+→N3FJP: {Callsign} {Band} {Mode}",
                deletedRecord.Callsign, deletedRecord.Band, deletedRecord.Mode);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            _logger?.LogError(ex, "Error routing N1MM+ deletion: {Callsign}", deletedRecord.Callsign);
        }
    }

    /// <summary>
    /// Gets the current outbound queue count (commands waiting for N3FJP reconnection).
    /// </summary>
    public int OutboundQueueCount => _outboundQueueCount;

    /// <summary>
    /// Sends a QSO to N1MM+ via TCP on the JTDX/Others TCP port (default 52001).
    /// Connects, sends ADIF, disconnects.
    /// </summary>
    private async Task SendToN1MmViaTcpAsync(QsoRecord record, CancellationToken ct)
    {
        var port = _configuration.N1MmInboundPort;
        var host = _configuration.N1MmHost ?? "127.0.0.1";
        var adif = BuildPlainAdif(record);

        var diagPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "n1mm_tcp_diag.txt");

        try
        {
            System.IO.File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] Connecting to {host}:{port}...\n");
            System.IO.File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] ADIF: {adif}\n");

            using var client = new System.Net.Sockets.TcpClient();
            await client.ConnectAsync(host, port, ct).ConfigureAwait(false);
            using var stream = client.GetStream();
            var data = System.Text.Encoding.UTF8.GetBytes(adif);
            await stream.WriteAsync(data, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            
            // Wait briefly for N1MM+ to process before disconnecting
            await Task.Delay(500, ct).ConfigureAwait(false);

            System.IO.File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] SUCCESS: Sent {data.Length} bytes for {record.Callsign}\n");
        }
        catch (Exception ex)
        {
            System.IO.File.AppendAllText(diagPath, $"[{DateTime.UtcNow:O}] ERROR: {ex.GetType().Name}: {ex.Message}\n");
        }
    }

    private string BuildPlainAdif(QsoRecord record)
    {
        var mode = record.Mode?.ToUpperInvariant() switch
        {
            "PH" or "USB" or "LSB" => "SSB",
            "CW" => "CW",
            "DIG" or "RTTY" => "RTTY",
            "FT8" => "FT8",
            "FT4" => "FT4",
            _ => record.Mode ?? "SSB"
        };

        var band = record.Band ?? "20M";
        var freqStr = "14.200";
        if (int.TryParse(band, out var mhz))
        {
            band = mhz switch
            {
                14 => "20M", 7 => "40M", 3 or 4 => "80M", 21 => "15M",
                28 or 29 => "10M", 50 => "6M", 144 => "2M", 10 => "30M",
                18 => "17M", 24 => "12M", 1 or 2 => "160M",
                _ => $"{mhz}M"
            };
            freqStr = mhz switch
            {
                14 => "14.200", 7 => "7.150", 3 or 4 => "3.550", 21 => "21.200",
                28 or 29 => "28.400", 50 => "50.100", 10 => "10.130",
                18 => "18.100", 24 => "24.930", 1 or 2 => "1.850",
                _ => "14.200"
            };
        }

        var qsoDate = DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var timeOn = DateTime.UtcNow.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);

        var sb = new System.Text.StringBuilder();
        sb.Append($"<call:{record.Callsign.Length}>{record.Callsign}");
        sb.Append($"<band:{band.Length}>{band}");
        sb.Append($"<mode:{mode.Length}>{mode}");
        sb.Append($"<freq:{freqStr.Length}>{freqStr}");
        sb.Append($"<qso_date:8>{qsoDate}");
        sb.Append($"<time_on:6>{timeOn}");
        sb.Append($"<rst_sent:2>59");
        sb.Append($"<rst_rcvd:2>59");

        if (record.ExchangeFields.TryGetValue("class", out var cls) && !string.IsNullOrEmpty(cls))
            sb.Append($"<class:{cls.Length}>{cls}");
        if (record.ExchangeFields.TryGetValue("section", out var sect) && !string.IsNullOrEmpty(sect))
            sb.Append($"<arrl_sect:{sect.Length}>{sect}");
        if (!string.IsNullOrEmpty(record.Exchange))
            sb.Append($"<srx_string:{record.Exchange.Length}>{record.Exchange}");

        sb.Append("<contest_id:2>FD");
        sb.Append("<eor>\n");

        return sb.ToString();
    }

    /// <summary>
    /// Sends a command to N3FJP, or queues it if the TCP connection is unavailable.
    /// Queue is bounded at MaxQueueSize (1000); oldest entries are discarded on overflow.
    /// </summary>
    private async Task SendOrQueueN3FjpCommandAsync(string command)
    {
        if (string.IsNullOrEmpty(command)) return;

        if (_n3FjpAdapter.State == ConnectionState.Connected)
        {
            try
            {
                var ct = _cts?.Token ?? CancellationToken.None;
                // N3FJP commands are multi-line (multiple <CMD> blocks)
                // Send each with a delay (N3FJP requires >=5ms between action commands)
                var lines = command.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    await _n3FjpAdapter.SendCommandAsync(line, ct).ConfigureAwait(false);
                    await Task.Delay(50, ct).ConfigureAwait(false); // 50ms delay for safety
                }
                return;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to send command to N3FJP, queueing for retry.");
            }
        }

        // Queue the command for later replay
        EnqueueCommand(command);
    }

    /// <summary>
    /// Enqueues a command, discarding oldest entries if the queue exceeds MaxQueueSize.
    /// </summary>
    private void EnqueueCommand(string command)
    {
        _outboundN3FjpQueue.Enqueue(command);
        var count = Interlocked.Increment(ref _outboundQueueCount);

        // Trim queue if over capacity
        while (count > MaxQueueSize)
        {
            if (_outboundN3FjpQueue.TryDequeue(out _))
            {
                count = Interlocked.Decrement(ref _outboundQueueCount);
                _logger?.LogWarning("Outbound N3FJP queue overflow: oldest command discarded. Queue size: {Count}", count);
            }
            else
            {
                break;
            }
        }
    }

    /// <summary>
    /// Replays all queued commands when the N3FJP connection is re-established.
    /// </summary>
    private async Task ReplayQueueAsync()
    {
        var ct = _cts?.Token ?? CancellationToken.None;

        _logger?.LogInformation("Replaying {Count} queued commands to N3FJP.", _outboundQueueCount);

        while (_outboundN3FjpQueue.TryDequeue(out var command))
        {
            Interlocked.Decrement(ref _outboundQueueCount);

            if (ct.IsCancellationRequested) break;
            if (_n3FjpAdapter.State != ConnectionState.Connected) break;

            try
            {
                await _n3FjpAdapter.SendCommandAsync(command, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _errorCount);
                _logger?.LogError(ex, "Error replaying queued command to N3FJP.");
                // Re-queue at front isn't possible with ConcurrentQueue, so we lose this command
                // on replay failure. Log the error for operator awareness.
                break;
            }
        }
    }

    /// <summary>
    /// Handles N3FJP adapter state changes. Replays queued commands on reconnect.
    /// </summary>
    private async void OnN3FjpStateChanged(object? sender, ConnectionStateChangedEventArgs e)
    {
        if (e.NewState == ConnectionState.Connected && _outboundQueueCount > 0)
        {
            await ReplayQueueAsync().ConfigureAwait(false);
        }
    }

    private void DiscardRecord(QsoRecord record, string reason)
    {
        _logger?.LogDebug("QSO discarded: {Reason} Callsign={Callsign}", reason, record.Callsign);
        QsoDiscarded?.Invoke(this, new QsoDiscardedEventArgs(record, reason));
    }

    private void OnQsoRouted(QsoRecord record, RoutingDirection direction)
    {
        var source = direction == RoutingDirection.N3FjpToN1Mm ? QsoSource.N3Fjp : QsoSource.N1Mm;
        var destination = direction == RoutingDirection.N3FjpToN1Mm ? QsoSource.N1Mm : QsoSource.N3Fjp;
        QsoRouted?.Invoke(this, new QsoRoutedEventArgs(record, direction, source, destination));
    }
}
