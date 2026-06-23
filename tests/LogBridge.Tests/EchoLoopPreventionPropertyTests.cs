using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;
using LogBridge.Core.Services;
using NSubstitute;

namespace LogBridge.Tests;

/// <summary>
/// Wrapper type carrying a QsoRecord with a non-null BridgeOriginId for echo-loop tests.
/// </summary>
public record struct EchoLoopQsoTestCase(
    string Callsign,
    string Band,
    string Mode,
    DateTime TimestampUtc,
    string BridgeOriginId);

/// <summary>
/// Custom Arbitrary generators for echo-loop prevention tests.
/// </summary>
public class EchoLoopPreventionArbitraries
{
    private static readonly string[] Bands = { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };
    private static readonly string[] Modes = { "SSB", "CW", "DIG", "FT8", "RTTY" };

    private static Gen<string> CallsignGen()
    {
        var charGen = Gen.Elements('A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X',
            'Y', 'Z', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return Gen.Choose(1, 12).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    /// <summary>
    /// Generates a non-empty, non-whitespace BridgeOriginId string (1-20 printable chars).
    /// </summary>
    private static Gen<string> BridgeOriginIdGen()
    {
        var charGen = Gen.Elements('A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X',
            'Y', 'Z', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9',
            'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'l', 'm',
            'n', 'o', 'p', 'q', 'r', 's', 't', 'u', 'v', 'w', 'x', 'y', 'z');
        return Gen.Choose(1, 20).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    public static Arbitrary<EchoLoopQsoTestCase> ArbitraryEchoLoopQsoTestCase()
    {
        var gen = CallsignGen().SelectMany(callsign =>
            Gen.Elements(Bands).SelectMany(band =>
                Gen.Elements(Modes).SelectMany(mode =>
                    BridgeOriginIdGen().SelectMany(originId =>
                        Gen.Choose(2020, 2025).SelectMany(year =>
                            Gen.Choose(1, 12).SelectMany(month =>
                                Gen.Choose(1, 28).SelectMany(day =>
                                    Gen.Choose(0, 23).SelectMany(hour =>
                                        Gen.Choose(0, 59).Select(minute =>
                                            new EchoLoopQsoTestCase(
                                                callsign,
                                                band,
                                                mode,
                                                new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Utc),
                                                originId))))))))));

        return Arb.From(gen);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 5: Echo-Loop Prevention
/// Validates: Requirements 3.5, 6.4, 7.5
///
/// For any QsoRecord that has a non-null BridgeOriginId, the QSO Router SHALL discard
/// the record without forwarding to any destination, regardless of the record's other field values.
/// </summary>
[Properties(Arbitrary = new[] { typeof(EchoLoopPreventionArbitraries) })]
public class EchoLoopPreventionPropertyTests
{
    private static QsoRecord CreateRecord(EchoLoopQsoTestCase testCase)
    {
        return new QsoRecord
        {
            Callsign = testCase.Callsign,
            Band = testCase.Band,
            Mode = testCase.Mode,
            TimestampUtc = testCase.TimestampUtc,
            BridgeOriginId = testCase.BridgeOriginId,
            Source = QsoSource.N3Fjp
        };
    }

    private static (QsoRouter router, IN3FjpTcpAdapter n3fjp, IN1MmUdpAdapter n1mm, IDuplicateIndex dupIndex, IQsoSerializer serializer) CreateRouter()
    {
        var n3fjp = Substitute.For<IN3FjpTcpAdapter>();
        var n1mm = Substitute.For<IN1MmUdpAdapter>();
        var dupIndex = Substitute.For<IDuplicateIndex>();
        var serializer = Substitute.For<IQsoSerializer>();

        // Set N3FJP adapter to Connected state so queue behavior doesn't interfere
        n3fjp.State.Returns(ConnectionState.Connected);

        var router = new QsoRouter(n3fjp, n1mm, dupIndex, serializer, new BridgeConfiguration());
        router.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        return (router, n3fjp, n1mm, dupIndex, serializer);
    }

    /// <summary>
    /// Property 5: Echo-Loop Prevention — N3FJP QSO path
    /// Records with non-null BridgeOriginId arriving from N3FJP are discarded without forwarding.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property EchoLoopRecords_FromN3Fjp_AreDiscardedWithoutForwarding(EchoLoopQsoTestCase testCase)
    {
        var (router, n3fjp, n1mm, dupIndex, serializer) = CreateRouter();
        var record = CreateRecord(testCase);

        bool discardEventFired = false;
        router.QsoDiscarded += (_, _) => discardEventFired = true;

        router.HandleN3FjpQsoAsync(record).GetAwaiter().GetResult();

        // N1MM adapter never receives a broadcast
        n1mm.DidNotReceive().BroadcastAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Serializer never invoked (no forwarding attempted)
        serializer.DidNotReceive().SerializeToN1MmXml(Arg.Any<QsoRecord>(), Arg.Any<N1MmMessageType>());
        // Duplicate index never updated
        dupIndex.DidNotReceive().Add(Arg.Any<DuplicateKey>(), Arg.Any<QsoRecord>());

        return discardEventFired
            .Label($"Expected QsoDiscarded event for record with BridgeOriginId='{testCase.BridgeOriginId}' via N3FJP QSO path");
    }

    /// <summary>
    /// Property 5: Echo-Loop Prevention — N1MM+ QSO path
    /// Records with non-null BridgeOriginId arriving from N1MM+ are discarded without forwarding.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property EchoLoopRecords_FromN1Mm_AreDiscardedWithoutForwarding(EchoLoopQsoTestCase testCase)
    {
        var (router, n3fjp, n1mm, dupIndex, serializer) = CreateRouter();
        var record = CreateRecord(testCase);

        bool discardEventFired = false;
        router.QsoDiscarded += (_, _) => discardEventFired = true;

        router.HandleN1MmQsoAsync(record).GetAwaiter().GetResult();

        // N3FJP adapter never receives a send command
        n3fjp.DidNotReceive().SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Serializer never invoked
        serializer.DidNotReceive().SerializeToN3FjpCommand(Arg.Any<QsoRecord>(), Arg.Any<N3FjpCommandType>());
        // Duplicate index never updated
        dupIndex.DidNotReceive().Add(Arg.Any<DuplicateKey>(), Arg.Any<QsoRecord>());

        return discardEventFired
            .Label($"Expected QsoDiscarded event for record with BridgeOriginId='{testCase.BridgeOriginId}' via N1MM+ QSO path");
    }

    /// <summary>
    /// Property 5: Echo-Loop Prevention — N3FJP Correction path
    /// Corrections with non-null BridgeOriginId are discarded without forwarding.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property EchoLoopRecords_Corrections_FromN3Fjp_AreDiscarded(EchoLoopQsoTestCase testCase)
    {
        var (router, _, n1mm, dupIndex, _) = CreateRouter();
        var record = CreateRecord(testCase);

        bool discardEventFired = false;
        router.QsoDiscarded += (_, _) => discardEventFired = true;

        router.HandleN3FjpCorrectionAsync(record).GetAwaiter().GetResult();

        // N1MM adapter never receives a broadcast
        n1mm.DidNotReceive().BroadcastAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Duplicate index never updated
        dupIndex.DidNotReceive().TryUpdate(
            Arg.Any<DuplicateKey>(), Arg.Any<DuplicateKey>(), Arg.Any<QsoRecord>());

        return discardEventFired
            .Label($"Expected QsoDiscarded event for correction with BridgeOriginId='{testCase.BridgeOriginId}' via N3FJP path");
    }

    /// <summary>
    /// Property 5: Echo-Loop Prevention — N1MM+ Correction path
    /// Corrections with non-null BridgeOriginId are discarded without forwarding.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property EchoLoopRecords_Corrections_FromN1Mm_AreDiscarded(EchoLoopQsoTestCase testCase)
    {
        var (router, n3fjp, _, dupIndex, _) = CreateRouter();
        var record = CreateRecord(testCase);

        bool discardEventFired = false;
        router.QsoDiscarded += (_, _) => discardEventFired = true;

        router.HandleN1MmCorrectionAsync(record).GetAwaiter().GetResult();

        // N3FJP adapter never receives a send command
        n3fjp.DidNotReceive().SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Duplicate index never updated
        dupIndex.DidNotReceive().TryUpdate(
            Arg.Any<DuplicateKey>(), Arg.Any<DuplicateKey>(), Arg.Any<QsoRecord>());

        return discardEventFired
            .Label($"Expected QsoDiscarded event for correction with BridgeOriginId='{testCase.BridgeOriginId}' via N1MM+ path");
    }

    /// <summary>
    /// Property 5: Echo-Loop Prevention — N3FJP Deletion path
    /// Deletions with non-null BridgeOriginId are discarded without forwarding.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property EchoLoopRecords_Deletions_FromN3Fjp_AreDiscarded(EchoLoopQsoTestCase testCase)
    {
        var (router, _, n1mm, dupIndex, _) = CreateRouter();
        var record = CreateRecord(testCase);

        bool discardEventFired = false;
        router.QsoDiscarded += (_, _) => discardEventFired = true;

        router.HandleN3FjpDeletionAsync(record).GetAwaiter().GetResult();

        // N1MM adapter never receives a broadcast
        n1mm.DidNotReceive().BroadcastAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Duplicate index never modified
        dupIndex.DidNotReceive().Remove(Arg.Any<DuplicateKey>());

        return discardEventFired
            .Label($"Expected QsoDiscarded event for deletion with BridgeOriginId='{testCase.BridgeOriginId}' via N3FJP path");
    }

    /// <summary>
    /// Property 5: Echo-Loop Prevention — N1MM+ Deletion path
    /// Deletions with non-null BridgeOriginId are discarded without forwarding.
    /// </summary>
    [Property(MaxTest = 100)]
    public Property EchoLoopRecords_Deletions_FromN1Mm_AreDiscarded(EchoLoopQsoTestCase testCase)
    {
        var (router, n3fjp, _, dupIndex, _) = CreateRouter();
        var record = CreateRecord(testCase);

        bool discardEventFired = false;
        router.QsoDiscarded += (_, _) => discardEventFired = true;

        router.HandleN1MmDeletionAsync(record).GetAwaiter().GetResult();

        // N3FJP adapter never receives a send command
        n3fjp.DidNotReceive().SendCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        // Duplicate index never modified
        dupIndex.DidNotReceive().Remove(Arg.Any<DuplicateKey>());

        return discardEventFired
            .Label($"Expected QsoDiscarded event for deletion with BridgeOriginId='{testCase.BridgeOriginId}' via N1MM+ path");
    }
}
