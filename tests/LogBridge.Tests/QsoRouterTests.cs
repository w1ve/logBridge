using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using LogBridge.Core.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace LogBridge.Tests;

/// <summary>
/// Unit tests for QsoRouter covering queue-on-disconnect, replay-on-reconnect,
/// correction forwarding, deletion forwarding, unmatched warnings, and error logging.
/// Validates: Requirements 4.5, 4.6, 6.5, 7.3
/// </summary>
public class QsoRouterTests : IAsyncLifetime
{
    private readonly IN3FjpTcpAdapter _mockN3Fjp;
    private readonly IN1MmUdpAdapter _mockN1Mm;
    private readonly IDuplicateIndex _mockDupIndex;
    private readonly IQsoSerializer _mockSerializer;
    private readonly ILogger<QsoRouter> _mockLogger;
    private QsoRouter _router;

    public QsoRouterTests()
    {
        _mockN3Fjp = Substitute.For<IN3FjpTcpAdapter>();
        _mockN1Mm = Substitute.For<IN1MmUdpAdapter>();
        _mockDupIndex = Substitute.For<IDuplicateIndex>();
        _mockSerializer = Substitute.For<IQsoSerializer>();
        _mockLogger = Substitute.For<ILogger<QsoRouter>>();

        _router = new QsoRouter(_mockN3Fjp, _mockN1Mm, _mockDupIndex, _mockSerializer, new BridgeConfiguration(), _mockLogger);
    }

    public async Task InitializeAsync()
    {
        await _router.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _router.StopAsync();
    }

    private static QsoRecord CreateTestRecord(string callsign = "W1AW", string band = "20m", string mode = "SSB")
    {
        return new QsoRecord
        {
            Callsign = callsign,
            Band = band,
            Mode = mode,
            TimestampUtc = DateTime.UtcNow
        };
    }

    #region Queue-on-Disconnect (Requirement 4.5)

    [Fact]
    public async Task HandleN1MmQsoAsync_WhenN3FjpDisconnected_QueuesCommand()
    {
        // Arrange
        _mockN3Fjp.State.Returns(ConnectionState.Disconnected);
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>())
            .Returns("ADD_QSO_CMD");

        var record = CreateTestRecord();

        // Act
        await _router.HandleN1MmQsoAsync(record);

        // Assert - command was NOT sent directly
        await _mockN3Fjp.DidNotReceive().SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Assert - queue count increased
        Assert.Equal(1, _router.OutboundQueueCount);
    }

    [Fact]
    public async Task HandleN1MmQsoAsync_WhenN3FjpConnected_SendsDirectly()
    {
        // Arrange
        _mockN3Fjp.State.Returns(ConnectionState.Connected);
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>())
            .Returns("ADD_QSO_CMD");

        var record = CreateTestRecord();

        // Act
        await _router.HandleN1MmQsoAsync(record);

        // Assert - command sent directly
        await _mockN3Fjp.Received(1).SendCommandAsync("ADD_QSO_CMD", Arg.Any<CancellationToken>());
        // Assert - queue remains empty
        Assert.Equal(0, _router.OutboundQueueCount);
    }

    [Fact]
    public async Task OutboundQueue_DiscardsOldest_WhenMaxSizeExceeded()
    {
        // Arrange - disconnect so all commands queue
        _mockN3Fjp.State.Returns(ConnectionState.Disconnected);
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>())
            .Returns(callInfo => $"CMD_{callInfo.ArgAt<QsoRecord>(0).Callsign}");

        // Act - queue 1001 commands (max is 1000)
        for (int i = 0; i < 1001; i++)
        {
            var record = CreateTestRecord(callsign: $"CALL{i}");
            await _router.HandleN1MmQsoAsync(record);
        }

        // Assert - queue is capped at 1000
        Assert.Equal(1000, _router.OutboundQueueCount);
    }

    #endregion

    #region Replay-on-Reconnect (Requirement 4.6)

    [Fact]
    public async Task OnN3FjpStateChanged_ToConnected_ReplaysQueuedCommands()
    {
        // Arrange - queue some commands while disconnected
        _mockN3Fjp.State.Returns(ConnectionState.Disconnected);
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>())
            .Returns("QUEUED_CMD");

        await _router.HandleN1MmQsoAsync(CreateTestRecord("W1AW"));
        await _router.HandleN1MmQsoAsync(CreateTestRecord("K1ABC"));
        await _router.HandleN1MmQsoAsync(CreateTestRecord("N2XYZ"));

        Assert.Equal(3, _router.OutboundQueueCount);

        // Now simulate reconnection
        _mockN3Fjp.State.Returns(ConnectionState.Connected);

        // Act - raise the StateChanged event
        _mockN3Fjp.StateChanged += Raise.EventWith(
            _mockN3Fjp,
            new ConnectionStateChangedEventArgs(ConnectionState.Disconnected, ConnectionState.Connected, "127.0.0.1:1100"));

        // Allow async handler to complete
        await Task.Delay(100);

        // Assert - all queued commands replayed
        await _mockN3Fjp.Received(3).SendCommandAsync("QUEUED_CMD", Arg.Any<CancellationToken>());
        Assert.Equal(0, _router.OutboundQueueCount);
    }

    [Fact]
    public async Task OnN3FjpStateChanged_ToDisconnected_DoesNotReplay()
    {
        // Arrange - queue a command while disconnected
        _mockN3Fjp.State.Returns(ConnectionState.Disconnected);
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>())
            .Returns("QUEUED_CMD");

        await _router.HandleN1MmQsoAsync(CreateTestRecord());
        Assert.Equal(1, _router.OutboundQueueCount);

        // Act - state changes to Disconnected (not Connected)
        _mockN3Fjp.StateChanged += Raise.EventWith(
            _mockN3Fjp,
            new ConnectionStateChangedEventArgs(ConnectionState.Connecting, ConnectionState.Disconnected, "127.0.0.1:1100"));

        await Task.Delay(100);

        // Assert - nothing sent, queue unchanged
        await _mockN3Fjp.DidNotReceive().SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(1, _router.OutboundQueueCount);
    }

    #endregion

    #region Correction Forwarding Updates Duplicate Index (Requirement 6.5)

    [Fact]
    public async Task HandleN3FjpCorrectionAsync_UpdatesDuplicateIndex()
    {
        // Arrange
        var record = CreateTestRecord("W1AW", "20m", "SSB");
        _mockDupIndex.IsDuplicate("W1AW", "20m", "SSB").Returns(true);
        _mockSerializer.SerializeToN1MmXml(Arg.Any<QsoRecord>(), N1MmMessageType.ContactReplace)
            .Returns("<ContactReplace/>");

        // Act
        await _router.HandleN3FjpCorrectionAsync(record);

        // Assert - TryUpdate was called on the duplicate index
        _mockDupIndex.Received(1).TryUpdate(
            Arg.Is<DuplicateKey>(k => k.Callsign == "W1AW" && k.Band == "20m" && k.Mode == "SSB"),
            Arg.Is<DuplicateKey>(k => k.Callsign == "W1AW" && k.Band == "20m" && k.Mode == "SSB"),
            Arg.Any<QsoRecord>());
    }

    [Fact]
    public async Task HandleN1MmCorrectionAsync_UpdatesDuplicateIndex()
    {
        // Arrange
        var record = CreateTestRecord("K1ABC", "40m", "CW");
        _mockN3Fjp.State.Returns(ConnectionState.Connected);
        _mockDupIndex.IsDuplicate("K1ABC", "40m", "CW").Returns(true);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), N3FjpCommandType.Update)
            .Returns("UPDATE_CMD");

        // Act
        await _router.HandleN1MmCorrectionAsync(record);

        // Assert - TryUpdate was called on the duplicate index
        _mockDupIndex.Received(1).TryUpdate(
            Arg.Is<DuplicateKey>(k => k.Callsign == "K1ABC" && k.Band == "40m" && k.Mode == "CW"),
            Arg.Is<DuplicateKey>(k => k.Callsign == "K1ABC" && k.Band == "40m" && k.Mode == "CW"),
            Arg.Any<QsoRecord>());

        // Assert - command was sent to N3FJP
        await _mockN3Fjp.Received(1).SendCommandAsync("UPDATE_CMD", Arg.Any<CancellationToken>());
    }

    #endregion

    #region Deletion Forwarding Removes from Duplicate Index (Requirement 6.5)

    [Fact]
    public async Task HandleN3FjpDeletionAsync_RemovesFromDuplicateIndex()
    {
        // Arrange
        var record = CreateTestRecord("W1AW", "20m", "SSB");
        _mockDupIndex.IsDuplicate("W1AW", "20m", "SSB").Returns(true);
        _mockSerializer.SerializeToN1MmXml(Arg.Any<QsoRecord>(), N1MmMessageType.ContactDelete)
            .Returns("<ContactDelete/>");

        // Act
        await _router.HandleN3FjpDeletionAsync(record);

        // Assert - Remove was called on the duplicate index
        _mockDupIndex.Received(1).Remove(
            Arg.Is<DuplicateKey>(k => k.Callsign == "W1AW" && k.Band == "20m" && k.Mode == "SSB"));
    }

    [Fact]
    public async Task HandleN1MmDeletionAsync_RemovesFromDuplicateIndex()
    {
        // Arrange
        var record = CreateTestRecord("N2XYZ", "15m", "FT8");
        _mockN3Fjp.State.Returns(ConnectionState.Connected);
        _mockDupIndex.IsDuplicate("N2XYZ", "15m", "FT8").Returns(true);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), N3FjpCommandType.Delete)
            .Returns("DELETE_CMD");

        // Act
        await _router.HandleN1MmDeletionAsync(record);

        // Assert - Remove was called
        _mockDupIndex.Received(1).Remove(
            Arg.Is<DuplicateKey>(k => k.Callsign == "N2XYZ" && k.Band == "15m" && k.Mode == "FT8"));

        // Assert - command was sent to N3FJP
        await _mockN3Fjp.Received(1).SendCommandAsync("DELETE_CMD", Arg.Any<CancellationToken>());
    }

    #endregion

    #region Unmatched Correction/Deletion Logs Warning (Requirement 7.3)

    [Fact]
    public async Task HandleN3FjpCorrectionAsync_WhenUnmatched_LogsWarningAndDoesNotForward()
    {
        // Arrange - IsDuplicate returns false (not in index)
        var record = CreateTestRecord("UNKNOWN", "10m", "SSB");
        _mockDupIndex.IsDuplicate("UNKNOWN", "10m", "SSB").Returns(false);

        // Act
        await _router.HandleN3FjpCorrectionAsync(record);

        // Assert - warning logged
        _mockLogger.Received().Log(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Unmatched correction from N3FJP")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        // Assert - nothing sent to N1MM+
        await _mockN1Mm.DidNotReceive().BroadcastAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleN1MmCorrectionAsync_WhenUnmatched_LogsWarningAndDoesNotForward()
    {
        // Arrange - IsDuplicate returns false (not in index)
        var record = CreateTestRecord("UNKNOWN", "10m", "CW");
        _mockDupIndex.IsDuplicate("UNKNOWN", "10m", "CW").Returns(false);

        // Act
        await _router.HandleN1MmCorrectionAsync(record);

        // Assert - warning logged
        _mockLogger.Received().Log(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Unmatched correction from N1MM+")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        // Assert - nothing sent to N3FJP
        await _mockN3Fjp.DidNotReceive().SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleN3FjpDeletionAsync_WhenUnmatched_LogsWarning()
    {
        // Arrange - IsDuplicate returns false
        var record = CreateTestRecord("GHOST", "80m", "SSB");
        _mockDupIndex.IsDuplicate("GHOST", "80m", "SSB").Returns(false);
        _mockSerializer.SerializeToN1MmXml(Arg.Any<QsoRecord>(), N1MmMessageType.ContactDelete)
            .Returns("<ContactDelete/>");

        // Act
        await _router.HandleN3FjpDeletionAsync(record);

        // Assert - warning logged for unmatched deletion
        _mockLogger.Received().Log(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Unmatched deletion from N3FJP")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task HandleN1MmDeletionAsync_WhenUnmatched_LogsWarning()
    {
        // Arrange - IsDuplicate returns false
        var record = CreateTestRecord("GHOST", "80m", "CW");
        _mockN3Fjp.State.Returns(ConnectionState.Connected);
        _mockDupIndex.IsDuplicate("GHOST", "80m", "CW").Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), N3FjpCommandType.Delete)
            .Returns("DELETE_CMD");

        // Act
        await _router.HandleN1MmDeletionAsync(record);

        // Assert - warning logged for unmatched deletion
        _mockLogger.Received().Log(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Unmatched deletion from N1MM+")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    #endregion

    #region Error Response from N3FJP Hub is Logged (Requirement 7.3)

    [Fact]
    public async Task HandleN1MmQsoAsync_WhenSendCommandThrows_LogsError()
    {
        // Arrange
        _mockN3Fjp.State.Returns(ConnectionState.Connected);
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>())
            .Returns("ADD_CMD");
        _mockN3Fjp.SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("N3FJP Hub returned error"));

        var record = CreateTestRecord();

        // Act
        await _router.HandleN1MmQsoAsync(record);

        // Assert - error is logged (command queued after send failure)
        _mockLogger.Received().Log(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Failed to send command to N3FJP")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        // The command is queued for retry after the send failure
        Assert.Equal(1, _router.OutboundQueueCount);
    }

    [Fact]
    public async Task HandleN3FjpQsoAsync_WhenBroadcastThrows_LogsError()
    {
        // Arrange
        _mockDupIndex.IsDuplicate(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(false);
        _mockSerializer.SerializeToN1MmXml(Arg.Any<QsoRecord>(), Arg.Any<N1MmMessageType>())
            .Returns("<ContactInfo/>");
        _mockN1Mm.BroadcastAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Broadcast failed"));

        var record = CreateTestRecord();

        // Act
        await _router.HandleN3FjpQsoAsync(record);

        // Assert - error is logged
        _mockLogger.Received().Log(
            Microsoft.Extensions.Logging.LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Error routing N3FJP")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        // Error count incremented
        Assert.Equal(1, _router.ErrorCount);
    }

    #endregion
}
