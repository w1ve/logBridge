using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Test case record for chat broadcast delivery property tests.
/// </summary>
public record struct ChatBroadcastTestCase(string SenderCallsign, string SenderBand, string ReceiverCallsign, string ReceiverBand, string MessageContent);

/// <summary>
/// Custom Arbitrary generators for chat broadcast delivery tests.
/// </summary>
public class ChatBroadcastArbitraries
{
    private static Gen<string> CallsignGen()
    {
        var charGen = Gen.Elements(
            'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T',
            'U', 'V', 'W', 'X', 'Y', 'Z',
            '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        return Gen.Choose(1, 6).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
                .Select(chars => new string(chars)));
    }

    private static Gen<string> BandGen()
    {
        return Gen.Elements("160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M");
    }

    private static Gen<string> MessageContentGen()
    {
        var charGen = Gen.Elements(
            'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j',
            'k', 'l', 'm', 'n', 'o', 'p', 'q', 'r', 's', 't',
            'u', 'v', 'w', 'x', 'y', 'z', ' ', '!', '?', '.');

        return Gen.Choose(1, 50).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
                .Select(chars => new string(chars)));
    }

    public static Arbitrary<ChatBroadcastTestCase> ArbitraryChatBroadcastTestCase()
    {
        var gen = CallsignGen().SelectMany(senderCallsign =>
            BandGen().SelectMany(senderBand =>
                CallsignGen().SelectMany(receiverCallsign =>
                    BandGen().SelectMany(receiverBand =>
                        MessageContentGen().Select(content =>
                            new ChatBroadcastTestCase(
                                senderCallsign,
                                senderBand,
                                // Ensure receiver has a different callsign by appending "R"
                                receiverCallsign == senderCallsign ? receiverCallsign + "R" : receiverCallsign,
                                receiverBand,
                                content))))));

        return Arb.From(gen);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 10: Chat Broadcast Delivery with Metadata
///
/// For any message sent by a registered chat client, the Chat Server SHALL deliver that
/// message to all other connected clients, and every delivered message SHALL include
/// the sender's callsign, sender's band identifier, and a UTC timestamp.
///
/// **Validates: Requirements 8.3, 8.6**
/// </summary>
[Properties(Arbitrary = new[] { typeof(ChatBroadcastArbitraries) })]
public class ChatBroadcastDeliveryPropertyTests : IAsyncLifetime
{
    private ChatServer _server = null!;
    private int _port;
    private CancellationTokenSource _cts = null!;

    public async Task InitializeAsync()
    {
        _server = new ChatServer();
        _cts = new CancellationTokenSource();

        // Find an available port
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        _port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        await _server.StartAsync(_port, _cts.Token);
        // Small delay to let the server start accepting connections
        await Task.Delay(50);
    }

    public async Task DisposeAsync()
    {
        _cts.Cancel();
        await _server.StopAsync();
        _server.Dispose();
        _cts.Dispose();
    }

    /// <summary>
    /// Property 10: All other connected clients receive a broadcast message with sender
    /// callsign, sender band, and UTC timestamp metadata.
    /// </summary>
    [Property(MaxTest = 100)]
    public async Task<Property> BroadcastMessage_DeliveredToAllOtherClients_WithMetadata(ChatBroadcastTestCase testCase)
    {
        var timestampBefore = DateTime.UtcNow;

        // Register sender
        using var senderClient = new TcpClient();
        await senderClient.ConnectAsync(System.Net.IPAddress.Loopback, _port);
        var senderStream = senderClient.GetStream();
        var senderWriter = new StreamWriter(senderStream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
        var senderReader = new StreamReader(senderStream, Encoding.UTF8, leaveOpen: true);

        await RegisterClientAsync(senderWriter, senderReader, testCase.SenderCallsign, testCase.SenderBand);

        // Register receiver 1
        using var receiver1Client = new TcpClient();
        await receiver1Client.ConnectAsync(System.Net.IPAddress.Loopback, _port);
        var receiver1Stream = receiver1Client.GetStream();
        var receiver1Writer = new StreamWriter(receiver1Stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
        var receiver1Reader = new StreamReader(receiver1Stream, Encoding.UTF8, leaveOpen: true);

        var receiver1Callsign = testCase.ReceiverCallsign;
        await RegisterClientAsync(receiver1Writer, receiver1Reader, receiver1Callsign, testCase.ReceiverBand);

        // Register receiver 2 with a different callsign
        var receiver2Callsign = "X" + testCase.ReceiverCallsign;
        if (receiver2Callsign == testCase.SenderCallsign || receiver2Callsign == receiver1Callsign)
            receiver2Callsign = "Z" + receiver2Callsign;

        using var receiver2Client = new TcpClient();
        await receiver2Client.ConnectAsync(System.Net.IPAddress.Loopback, _port);
        var receiver2Stream = receiver2Client.GetStream();
        var receiver2Writer = new StreamWriter(receiver2Stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
        var receiver2Reader = new StreamReader(receiver2Stream, Encoding.UTF8, leaveOpen: true);

        await RegisterClientAsync(receiver2Writer, receiver2Reader, receiver2Callsign, testCase.ReceiverBand);

        // Send a broadcast message from the sender
        var messagePayload = JsonSerializer.Serialize(new { type = "message", content = testCase.MessageContent });
        await senderWriter.WriteLineAsync(messagePayload);

        // Wait a brief moment for broadcast delivery
        await Task.Delay(100);

        var timestampAfter = DateTime.UtcNow;

        // Read the broadcast message from both receivers
        var receiver1Msg = await ReadChatMessageAsync(receiver1Reader);
        var receiver2Msg = await ReadChatMessageAsync(receiver2Reader);

        // Also, the sender should receive the message (server broadcasts to all including sender)
        var senderMsg = await ReadChatMessageAsync(senderReader);

        // Verify receiver 1 got the message with correct metadata
        var r1Valid = receiver1Msg != null
            && receiver1Msg.Value.Sender == testCase.SenderCallsign
            && receiver1Msg.Value.Band == testCase.SenderBand
            && receiver1Msg.Value.Content == testCase.MessageContent
            && !string.IsNullOrEmpty(receiver1Msg.Value.Timestamp)
            && IsValidUtcTimestamp(receiver1Msg.Value.Timestamp, timestampBefore, timestampAfter);

        // Verify receiver 2 got the message with correct metadata
        var r2Valid = receiver2Msg != null
            && receiver2Msg.Value.Sender == testCase.SenderCallsign
            && receiver2Msg.Value.Band == testCase.SenderBand
            && receiver2Msg.Value.Content == testCase.MessageContent
            && !string.IsNullOrEmpty(receiver2Msg.Value.Timestamp)
            && IsValidUtcTimestamp(receiver2Msg.Value.Timestamp, timestampBefore, timestampAfter);

        return (r1Valid && r2Valid)
            .Label($"Sender='{testCase.SenderCallsign}', Band='{testCase.SenderBand}', Content='{testCase.MessageContent}': " +
                   $"R1 valid={r1Valid} (msg={receiver1Msg}), R2 valid={r2Valid} (msg={receiver2Msg})");
    }

    /// <summary>
    /// Registers a client with the chat server and consumes the ack response.
    /// Skips any interleaved notifications (clientJoined, clientLeft) until ack or error is received.
    /// </summary>
    private static async Task RegisterClientAsync(StreamWriter writer, StreamReader reader, string callsign, string band)
    {
        var registerMsg = JsonSerializer.Serialize(new { type = "register", callsign, band });
        await writer.WriteLineAsync(registerMsg);

        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        while (true)
        {
            var response = await reader.ReadLineAsync(readCts.Token);

            if (response == null)
                throw new InvalidOperationException($"No response received during registration of '{callsign}'");

            using var doc = JsonDocument.Parse(response);
            var responseType = doc.RootElement.GetProperty("type").GetString();

            if (responseType == "ack")
                return; // Registration succeeded

            if (responseType == "error")
                throw new InvalidOperationException($"Registration failed for '{callsign}': {response}");

            // Skip notifications (clientJoined, clientLeft, etc.) and keep reading
        }
    }

    /// <summary>
    /// Reads a chat message from the stream, skipping any interleaved notifications.
    /// Returns null if no chat message available within the timeout.
    /// </summary>
    private static async Task<ChatBroadcastMessage?> ReadChatMessageAsync(StreamReader reader)
    {
        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync(readCts.Token);
                if (line == null) return null;

                using var doc = JsonDocument.Parse(line);
                var msgType = doc.RootElement.GetProperty("type").GetString();

                if (msgType == "chat")
                {
                    return new ChatBroadcastMessage(
                        Sender: doc.RootElement.GetProperty("sender").GetString() ?? "",
                        Band: doc.RootElement.GetProperty("band").GetString() ?? "",
                        Timestamp: doc.RootElement.GetProperty("timestamp").GetString() ?? "",
                        Content: doc.RootElement.GetProperty("content").GetString() ?? "",
                        IsPrivate: doc.RootElement.GetProperty("isPrivate").GetBoolean()
                    );
                }

                // Skip non-chat messages (clientJoined, clientLeft, etc.) and keep reading
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Validates that a timestamp string is a valid UTC time within the expected window.
    /// </summary>
    private static bool IsValidUtcTimestamp(string timestamp, DateTime before, DateTime after)
    {
        if (!DateTime.TryParse(timestamp, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
            return false;

        // Allow 2 seconds of margin for processing delays
        var lowerBound = before.AddSeconds(-2);
        var upperBound = after.AddSeconds(2);

        return parsed >= lowerBound && parsed <= upperBound;
    }

    private record struct ChatBroadcastMessage(string Sender, string Band, string Timestamp, string Content, bool IsPrivate);
}
