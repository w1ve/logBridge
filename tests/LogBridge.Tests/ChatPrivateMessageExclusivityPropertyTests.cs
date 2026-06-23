using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Test case for private message exclusivity: a sender, a target, a bystander,
/// and random message content.
/// </summary>
public record struct PrivateMessageExclusivityTestCase(
    string SenderCallsign,
    string SenderBand,
    string TargetCallsign,
    string TargetBand,
    string BystanderCallsign,
    string BystanderBand,
    string MessageContent);

/// <summary>
/// Custom Arbitrary generators for Chat Private Message Exclusivity tests.
/// </summary>
public class ChatPrivateMessageExclusivityArbitraries
{
    private static readonly string[] Bands = { "160M", "80M", "40M", "20M", "15M", "10M", "6M", "2M" };

    private static Gen<string> CallsignGen()
    {
        var charGen = Gen.Elements('A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X',
            'Y', 'Z', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return Gen.Choose(2, 8).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    private static Gen<string> MessageContentGen()
    {
        // Generate message content 1-50 chars, printable ASCII
        var charGen = Gen.Choose(32, 126).Select(c => (char)c);
        return Gen.Choose(1, 50).SelectMany(length =>
            Gen.ArrayOf(charGen, length)
               .Select(chars => new string(chars)));
    }

    /// <summary>
    /// Generates three distinct callsigns (sender, target, bystander) with bands and message content.
    /// </summary>
    public static Arbitrary<PrivateMessageExclusivityTestCase> ArbitraryPrivateMessageExclusivityTestCase()
    {
        var gen = CallsignGen().SelectMany(sender =>
            CallsignGen().SelectMany(target =>
                CallsignGen().SelectMany(bystander =>
                    Gen.Elements(Bands).SelectMany(senderBand =>
                        Gen.Elements(Bands).SelectMany(targetBand =>
                            Gen.Elements(Bands).SelectMany(bystanderBand =>
                                MessageContentGen().Select(content =>
                                    new PrivateMessageExclusivityTestCase(
                                        sender,
                                        senderBand,
                                        target,
                                        targetBand,
                                        bystander,
                                        bystanderBand,
                                        content))))))));

        // Filter to ensure all callsigns are distinct (case-insensitive)
        var filtered = gen.Where(tc =>
            !string.Equals(tc.SenderCallsign, tc.TargetCallsign, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(tc.SenderCallsign, tc.BystanderCallsign, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(tc.TargetCallsign, tc.BystanderCallsign, StringComparison.OrdinalIgnoreCase));

        return Arb.From(filtered);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 11: Chat Private Message Exclusivity
/// Validates: Requirements 8.4
///
/// For any private message addressed to a specific callsign, the Chat Server SHALL deliver
/// the message only to the client registered with that target callsign and to no other
/// connected client.
/// </summary>
public class ChatPrivateMessageExclusivityPropertyTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Property 11: Chat Private Message Exclusivity
    /// When a client sends a private message targeting another client, only the target
    /// receives the message (plus sender confirmation). The bystander receives nothing.
    /// </summary>
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ChatPrivateMessageExclusivityArbitraries) })]
    public Property PrivateMessage_IsDeliveredOnlyToTarget_NotToBystander(PrivateMessageExclusivityTestCase testCase)
    {
        var result = RunPrivateMessageTestAsync(testCase).GetAwaiter().GetResult();
        return result.success.Label(result.message);
    }

    private async Task<(bool success, string message)> RunPrivateMessageTestAsync(PrivateMessageExclusivityTestCase testCase)
    {
        // Start a ChatServer on a random available port
        using var chatServer = new ChatServer();
        var portListener = new TcpListener(IPAddress.Loopback, 0);
        portListener.Start();
        int port = ((IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await chatServer.StartAsync(port, cts.Token);

        try
        {
            // Connect and register sender
            var (sSuc, sClient, sReader, sWriter) = await ConnectAndRegisterAsync(
                port, testCase.SenderCallsign, testCase.SenderBand, cts.Token);
            if (!sSuc)
            {
                sClient?.Dispose();
                return (false, $"Failed to register sender '{testCase.SenderCallsign}'");
            }

            await Task.Delay(30, cts.Token);

            // Connect and register target
            var (tSuc, tClient, tReader, tWriter) = await ConnectAndRegisterAsync(
                port, testCase.TargetCallsign, testCase.TargetBand, cts.Token);
            if (!tSuc)
            {
                sClient!.Dispose();
                tClient?.Dispose();
                return (false, $"Failed to register target '{testCase.TargetCallsign}'");
            }

            await Task.Delay(30, cts.Token);

            // Connect and register bystander
            var (bSuc, bClient, bReader, bWriter) = await ConnectAndRegisterAsync(
                port, testCase.BystanderCallsign, testCase.BystanderBand, cts.Token);
            if (!bSuc)
            {
                sClient!.Dispose();
                tClient!.Dispose();
                bClient?.Dispose();
                return (false, $"Failed to register bystander '{testCase.BystanderCallsign}'");
            }

            await Task.Delay(50, cts.Token);

            // Drain all notification messages (clientJoined, etc.) from all streams
            await DrainAvailableMessages(sReader!);
            await DrainAvailableMessages(tReader!);
            await DrainAvailableMessages(bReader!);

            // Send private message from sender to target
            var privateMsg = JsonSerializer.Serialize(new
            {
                type = "private",
                target = testCase.TargetCallsign,
                content = testCase.MessageContent
            }, JsonOptions);
            await sWriter!.WriteLineAsync(privateMsg);

            // Wait for delivery
            await Task.Delay(200, cts.Token);

            // Target should receive the private message
            var targetReceived = await TryReadChatMessageAsync(tReader!);
            // Sender should receive a confirmation
            var senderReceived = await TryReadChatMessageAsync(sReader!);
            // Bystander should NOT receive anything
            var bystanderReceived = await TryReadChatMessageAsync(bReader!);

            // Cleanup
            sClient!.Close();
            tClient!.Close();
            bClient!.Close();

            // Validate target received correctly
            bool targetGotMessage = false;
            if (targetReceived != null)
            {
                targetGotMessage =
                    targetReceived.Value.GetProperty("type").GetString() == "chat" &&
                    targetReceived.Value.GetProperty("content").GetString() == testCase.MessageContent &&
                    targetReceived.Value.GetProperty("isPrivate").GetBoolean() &&
                    string.Equals(targetReceived.Value.GetProperty("target").GetString(),
                        testCase.TargetCallsign, StringComparison.OrdinalIgnoreCase);
            }

            // Validate sender received confirmation
            bool senderGotConfirmation = false;
            if (senderReceived != null)
            {
                senderGotConfirmation =
                    senderReceived.Value.GetProperty("type").GetString() == "chat" &&
                    senderReceived.Value.GetProperty("content").GetString() == testCase.MessageContent &&
                    senderReceived.Value.GetProperty("isPrivate").GetBoolean();
            }

            // Validate bystander received nothing
            bool bystanderGotNothing = bystanderReceived == null;

            if (!targetGotMessage)
                return (false, $"Target '{testCase.TargetCallsign}' did not receive the private message");
            if (!senderGotConfirmation)
                return (false, $"Sender '{testCase.SenderCallsign}' did not receive confirmation");
            if (!bystanderGotNothing)
                return (false, $"Bystander '{testCase.BystanderCallsign}' received a private message not addressed to them");

            return (true, "Private message delivered exclusively to target; sender got confirmation; bystander received nothing");
        }
        finally
        {
            await chatServer.StopAsync();
        }
    }

    /// <summary>
    /// Connects a TCP client and registers with the ChatServer.
    /// </summary>
    private static async Task<(bool Success, TcpClient? Client, StreamReader? Reader, StreamWriter? Writer)>
        ConnectAndRegisterAsync(int port, string callsign, string band, CancellationToken ct)
    {
        TcpClient? client = null;
        try
        {
            client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, ct);

            var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            var writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };

            var registerMsg = JsonSerializer.Serialize(new { type = "register", callsign, band }, JsonOptions);
            await writer.WriteLineAsync(registerMsg);

            // Read ack with timeout
            using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var responseLine = await reader.ReadLineAsync(readCts.Token);

            if (responseLine == null)
                return (false, client, reader, writer);

            using var doc = JsonDocument.Parse(responseLine);
            var responseType = doc.RootElement.GetProperty("type").GetString();

            return (responseType == "ack", client, reader, writer);
        }
        catch
        {
            client?.Dispose();
            return (false, null, null, null);
        }
    }

    /// <summary>
    /// Drains all available messages from a stream (non-blocking).
    /// </summary>
    private static async Task DrainAvailableMessages(StreamReader reader)
    {
        var baseStream = reader.BaseStream as NetworkStream;
        if (baseStream == null) return;

        while (baseStream.DataAvailable)
        {
            await reader.ReadLineAsync();
        }
    }

    /// <summary>
    /// Tries to read a chat message from the stream with a short timeout.
    /// Returns null if no chat message arrives within timeout.
    /// </summary>
    private static async Task<JsonElement?> TryReadChatMessageAsync(StreamReader reader)
    {
        var baseStream = reader.BaseStream as NetworkStream;
        if (baseStream == null)
            return null;

        using var readCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try
        {
            while (!readCts.Token.IsCancellationRequested)
            {
                if (baseStream.DataAvailable)
                {
                    var line = await reader.ReadLineAsync(readCts.Token);
                    if (line == null) return null;

                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "chat")
                    {
                        return root.Clone();
                    }
                    // Skip non-chat messages (clientJoined, etc.)
                }
                else
                {
                    await Task.Delay(10, readCts.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Timeout — no message received
        }

        return null;
    }
}
