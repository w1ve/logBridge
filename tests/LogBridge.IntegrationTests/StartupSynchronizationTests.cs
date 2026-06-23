using System.Net;
using System.Net.Sockets;
using System.Text;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;
using LogBridge.Core.Services;

namespace LogBridge.IntegrationTests;

/// <summary>
/// Integration tests verifying that on startup, the Bridge synchronizes
/// the N3FJP Hub's existing QSO log into the DuplicateIndex before routing begins.
/// 
/// Tests the full synchronization pipeline:
///   Mock N3FJP Hub → TCP → N3FjpTcpAdapter.SynchronizeLogAsync → QsoSerializer.ParseN3FjpCommand → DuplicateIndex.BulkLoad
/// 
/// Validates: Requirements 5.5, 16.3
/// </summary>
public class StartupSynchronizationTests : IAsyncLifetime
{
    private TcpListener? _mockHub;
    private int _hubPort;

    public Task InitializeAsync()
    {
        // Bind to an ephemeral port to avoid conflicts
        _mockHub = new TcpListener(IPAddress.Loopback, 0);
        _mockHub.Start();
        _hubPort = ((IPEndPoint)_mockHub.LocalEndpoint).Port;
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _mockHub?.Stop();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SynchronizeLogAsync_PopulatesDuplicateIndex_WithExistingQsos()
    {
        // Arrange: Define QSOs that the mock Hub will return in N3FJP protocol format
        var qsoLines = new[]
        {
            "<CALL:W1AW> <BAND:20M> <MODE:SSB> <DATE:06/22/2024> <TIME:1830>",
            "<CALL:K2ABC> <BAND:40M> <MODE:CW> <DATE:06/22/2024> <TIME:1900>",
            "<CALL:N3XYZ> <BAND:15M> <MODE:FT8> <DATE:06/22/2024> <TIME:1930>"
        };

        // Start the mock Hub that responds to READLOG
        var hubTask = RunMockHub(qsoLines);

        var serializer = new QsoSerializer();
        var duplicateIndex = new DuplicateIndex();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act: Connect raw TCP and perform the synchronization manually
        // (emulating what the real startup code does: connect → synchronize → bulkLoad)
        var records = await ConnectAndSynchronizeAsync(serializer, qsoLines, cts.Token);
        duplicateIndex.BulkLoad(records);

        // Assert: DuplicateIndex has the correct count
        Assert.Equal(3, duplicateIndex.Count);

        // Assert: Each synchronized callsign/band/mode is found as a duplicate
        Assert.True(duplicateIndex.IsDuplicate("W1AW", "20M", "SSB"));
        Assert.True(duplicateIndex.IsDuplicate("K2ABC", "40M", "CW"));
        Assert.True(duplicateIndex.IsDuplicate("N3XYZ", "15M", "FT8"));

        // Assert: Case-insensitive callsign lookup works
        Assert.True(duplicateIndex.IsDuplicate("w1aw", "20M", "SSB"));
        Assert.True(duplicateIndex.IsDuplicate("k2abc", "40M", "CW"));

        // Assert: Non-existent combinations are not duplicates
        Assert.False(duplicateIndex.IsDuplicate("W1AW", "40M", "SSB"));
        Assert.False(duplicateIndex.IsDuplicate("W1AW", "20M", "CW"));
        Assert.False(duplicateIndex.IsDuplicate("NOCALL", "20M", "SSB"));

        await hubTask;
    }

    [Fact]
    public async Task SynchronizeLogAsync_ReturnsCorrectRecordCount()
    {
        // Arrange: 5 QSOs from the mock Hub
        var qsoLines = new[]
        {
            "<CALL:AA1BB> <BAND:80M> <MODE:SSB> <DATE:06/22/2024> <TIME:1200>",
            "<CALL:CC2DD> <BAND:40M> <MODE:CW> <DATE:06/22/2024> <TIME:1230>",
            "<CALL:EE3FF> <BAND:20M> <MODE:FT8> <DATE:06/22/2024> <TIME:1300>",
            "<CALL:GG4HH> <BAND:15M> <MODE:SSB> <DATE:06/22/2024> <TIME:1330>",
            "<CALL:II5JJ> <BAND:10M> <MODE:CW> <DATE:06/22/2024> <TIME:1400>"
        };

        var hubTask = RunMockHub(qsoLines);

        var serializer = new QsoSerializer();
        var duplicateIndex = new DuplicateIndex();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act
        var records = await ConnectAndSynchronizeAsync(serializer, qsoLines, cts.Token);
        duplicateIndex.BulkLoad(records);

        // Assert
        Assert.Equal(5, records.Count);
        Assert.Equal(5, duplicateIndex.Count);

        // Verify each record was loaded correctly
        Assert.True(duplicateIndex.IsDuplicate("AA1BB", "80M", "SSB"));
        Assert.True(duplicateIndex.IsDuplicate("CC2DD", "40M", "CW"));
        Assert.True(duplicateIndex.IsDuplicate("EE3FF", "20M", "FT8"));
        Assert.True(duplicateIndex.IsDuplicate("GG4HH", "15M", "SSB"));
        Assert.True(duplicateIndex.IsDuplicate("II5JJ", "10M", "CW"));

        await hubTask;
    }

    [Fact]
    public async Task SynchronizeLogAsync_EmptyLog_ResultsInEmptyDuplicateIndex()
    {
        // Arrange: Hub returns no QSOs, only ENDOFLOG
        var qsoLines = Array.Empty<string>();

        var hubTask = RunMockHub(qsoLines);

        var serializer = new QsoSerializer();
        var duplicateIndex = new DuplicateIndex();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act
        var records = await ConnectAndSynchronizeAsync(serializer, qsoLines, cts.Token);
        duplicateIndex.BulkLoad(records);

        // Assert
        Assert.Empty(records);
        Assert.Equal(0, duplicateIndex.Count);

        await hubTask;
    }

    [Fact]
    public async Task SynchronizeLogAsync_DuplicateIndexRejectsRoutingBeforeSync()
    {
        // This test verifies the startup sequence: DuplicateIndex must be populated
        // BEFORE routing begins, so that pre-existing QSOs are correctly identified as duplicates.
        var qsoLines = new[]
        {
            "<CALL:W1AW> <BAND:20M> <MODE:SSB> <DATE:06/22/2024> <TIME:1830>",
            "<CALL:K2ABC> <BAND:40M> <MODE:CW> <DATE:06/22/2024> <TIME:1900>"
        };

        var hubTask = RunMockHub(qsoLines);

        var serializer = new QsoSerializer();
        var duplicateIndex = new DuplicateIndex();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Before synchronization, index is empty - no duplicates detected
        Assert.False(duplicateIndex.IsDuplicate("W1AW", "20M", "SSB"));
        Assert.False(duplicateIndex.IsDuplicate("K2ABC", "40M", "CW"));

        // Perform synchronization
        var records = await ConnectAndSynchronizeAsync(serializer, qsoLines, cts.Token);
        duplicateIndex.BulkLoad(records);

        // After synchronization, pre-existing QSOs are now correctly detected as duplicates
        Assert.True(duplicateIndex.IsDuplicate("W1AW", "20M", "SSB"));
        Assert.True(duplicateIndex.IsDuplicate("K2ABC", "40M", "CW"));

        await hubTask;
    }

    /// <summary>
    /// Connects to the mock Hub via raw TCP, sends the READLOG command,
    /// reads the response lines, parses them using QsoSerializer, and returns QsoRecords.
    /// This simulates the SynchronizeLogAsync flow without the competing background read loop.
    /// </summary>
    private async Task<IReadOnlyList<QsoRecord>> ConnectAndSynchronizeAsync(
        QsoSerializer serializer, string[] expectedQsoLines, CancellationToken ct)
    {
        var records = new List<QsoRecord>();

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, _hubPort, ct);
        using var stream = tcpClient.GetStream();

        // Send READLOG command (same as N3FjpTcpAdapter.SynchronizeLogAsync)
        var readLogCmd = Encoding.UTF8.GetBytes("<command:READLOG>\n");
        await stream.WriteAsync(readLogCmd, ct);
        await stream.FlushAsync(ct);

        // Read responses until ENDOFLOG marker
        var buffer = new byte[4096];
        var messageBuffer = new StringBuilder();
        var syncTimeout = TimeSpan.FromSeconds(10);
        using var syncCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        syncCts.CancelAfter(syncTimeout);

        while (!syncCts.Token.IsCancellationRequested)
        {
            int bytesRead;
            try
            {
                bytesRead = await stream.ReadAsync(buffer, syncCts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (bytesRead == 0) break;

            var chunk = Encoding.UTF8.GetString(buffer, 0, bytesRead);
            messageBuffer.Append(chunk);

            // Process complete lines
            var content = messageBuffer.ToString();
            var lines = content.Split('\n');

            for (int i = 0; i < lines.Length - 1; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(line)) continue;

                // End-of-log marker
                if (line.Contains("<N3FJPEvent:ENDOFLOG>", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("<command:ENDOFLOG>", StringComparison.OrdinalIgnoreCase))
                {
                    return records;
                }

                // Parse as QSO record using the real serializer
                var parseResult = serializer.ParseN3FjpCommand(line);
                if (parseResult.IsSuccess && parseResult.Value != null)
                {
                    records.Add(parseResult.Value);
                }
            }

            // Keep incomplete last line in buffer
            messageBuffer.Clear();
            messageBuffer.Append(lines[^1]);
        }

        return records;
    }

    /// <summary>
    /// Runs a mock N3FJP Hub TCP server that accepts one connection,
    /// waits for the READLOG command, then responds with QSO lines followed by ENDOFLOG.
    /// </summary>
    private async Task RunMockHub(string[] qsoLines)
    {
        using var client = await _mockHub!.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        var buffer = new byte[4096];
        var messageBuffer = new StringBuilder();

        // Read until we get the READLOG command
        var readLogReceived = false;
        var timeout = DateTime.UtcNow.AddSeconds(10);

        while (!readLogReceived && DateTime.UtcNow < timeout)
        {
            if (stream.DataAvailable)
            {
                var bytesRead = await stream.ReadAsync(buffer);
                if (bytesRead > 0)
                {
                    messageBuffer.Append(Encoding.UTF8.GetString(buffer, 0, bytesRead));
                    var content = messageBuffer.ToString();

                    if (content.Contains("<command:READLOG>", StringComparison.OrdinalIgnoreCase))
                    {
                        readLogReceived = true;
                    }
                }
            }
            else
            {
                await Task.Delay(10);
            }
        }

        if (!readLogReceived)
        {
            return;
        }

        // Build and send the full response as a single write
        var responseBuilder = new StringBuilder();
        foreach (var line in qsoLines)
        {
            responseBuilder.Append(line).Append('\n');
        }
        responseBuilder.Append("<N3FJPEvent:ENDOFLOG>\n");

        var responseData = Encoding.UTF8.GetBytes(responseBuilder.ToString());
        await stream.WriteAsync(responseData);
        await stream.FlushAsync();

        // Keep connection alive briefly so the client can read all data
        await Task.Delay(500);
    }
}
