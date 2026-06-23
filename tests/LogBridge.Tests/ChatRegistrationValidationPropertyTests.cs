using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Test case record for chat registration property tests.
/// </summary>
public record struct ChatRegistrationTestCase(string Callsign, string Band);

/// <summary>
/// Custom Arbitrary generators for chat registration validation tests.
/// </summary>
public class ChatRegistrationArbitraries
{
    private static Gen<string> StringOfLength(int minLength, int maxLength)
    {
        var charGen = Gen.Elements(
            'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
            'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T',
            'U', 'V', 'W', 'X', 'Y', 'Z',
            '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        return Gen.Choose(minLength, maxLength).SelectMany(length =>
        {
            if (length == 0)
                return Gen.Constant(string.Empty);
            return Gen.ArrayOf(charGen, length)
                .Select(chars => new string(chars));
        });
    }

    public static Arbitrary<ChatRegistrationTestCase> ArbitraryChatRegistrationTestCase()
    {
        // Generate callsigns from 0-20 chars (includes empty and too-long cases)
        var callsignGen = StringOfLength(0, 20);
        // Generate bands from 0-15 chars (includes empty and too-long cases)
        var bandGen = StringOfLength(0, 15);

        var gen = callsignGen.SelectMany(callsign =>
            bandGen.Select(band =>
                new ChatRegistrationTestCase(callsign, band)));

        return Arb.From(gen);
    }
}

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 9: Chat Registration Validation
///
/// For any connection attempt to the Chat Server, the server SHALL accept the registration
/// if and only if the callsign is non-empty (up to 12 characters), the band identifier is
/// non-empty (up to 10 characters), and no other active connection is already registered
/// with the same callsign.
///
/// **Validates: Requirements 8.2, 8.8, 8.10**
/// </summary>
[Properties(Arbitrary = new[] { typeof(ChatRegistrationArbitraries) })]
public class ChatRegistrationValidationPropertyTests : IAsyncLifetime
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
    /// Property: Registration succeeds if and only if callsign is non-empty and ≤12 chars,
    /// band is non-empty and ≤10 chars, and callsign is not already taken.
    /// </summary>
    [Property(MaxTest = 100)]
    public async Task<Property> Registration_AcceptsIfAndOnlyIf_Valid(ChatRegistrationTestCase testCase)
    {
        var callsign = testCase.Callsign;
        var band = testCase.Band;

        bool expectedSuccess = !string.IsNullOrWhiteSpace(callsign)
                            && callsign.Length <= 12
                            && !string.IsNullOrWhiteSpace(band)
                            && band.Length <= 10;

        var (success, _) = await TryRegisterAsync(callsign, band);

        return (success == expectedSuccess)
            .Label($"Callsign='{callsign}' (len={callsign.Length}), Band='{band}' (len={band.Length}): " +
                   $"expected {(expectedSuccess ? "accept" : "reject")} but got {(success ? "accept" : "reject")}");
    }

    /// <summary>
    /// Property: Duplicate callsign detection - registering the same callsign twice
    /// results in the second attempt being rejected.
    /// </summary>
    [Property(MaxTest = 100)]
    public async Task<Property> DuplicateCallsign_IsRejected(ChatRegistrationTestCase testCase)
    {
        var callsign = testCase.Callsign;
        var band = testCase.Band;

        bool isValidInput = !string.IsNullOrWhiteSpace(callsign)
                         && callsign.Length <= 12
                         && !string.IsNullOrWhiteSpace(band)
                         && band.Length <= 10;

        // Only test duplicate detection when input is valid
        if (!isValidInput)
        {
            return true.Label("Skipped: input is invalid, not testing duplicate detection");
        }

        // First registration should succeed
        var (firstSuccess, firstClient) = await TryRegisterAsync(callsign, band);
        if (!firstSuccess)
        {
            firstClient?.Dispose();
            return false.Label($"First registration of valid callsign '{callsign}' should have succeeded");
        }

        // Second registration with same callsign should fail (duplicate)
        var (secondSuccess, secondClient) = await TryRegisterAsync(callsign, band);
        secondClient?.Dispose();
        firstClient?.Dispose();

        return (!secondSuccess)
            .Label($"Second registration of callsign '{callsign}' should be rejected as duplicate");
    }

    /// <summary>
    /// Attempts to register a client with the chat server.
    /// Returns (success, tcpClient) - caller must dispose the TcpClient.
    /// </summary>
    private async Task<(bool Success, TcpClient? Client)> TryRegisterAsync(string callsign, string band)
    {
        TcpClient? client = null;
        try
        {
            client = new TcpClient();
            await client.ConnectAsync(System.Net.IPAddress.Loopback, _port);

            var stream = client.GetStream();
            var registerMsg = JsonSerializer.Serialize(new { type = "register", callsign, band });
            var data = Encoding.UTF8.GetBytes(registerMsg + "\n");
            await stream.WriteAsync(data);
            await stream.FlushAsync();

            // Read response with timeout
            using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            var responseLine = await reader.ReadLineAsync(readCts.Token);

            if (responseLine == null)
            {
                return (false, client);
            }

            using var doc = JsonDocument.Parse(responseLine);
            var responseType = doc.RootElement.GetProperty("type").GetString();

            if (responseType == "ack")
            {
                return (true, client);
            }

            return (false, client);
        }
        catch (Exception)
        {
            client?.Dispose();
            return (false, null);
        }
    }
}
