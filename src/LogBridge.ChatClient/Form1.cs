using System.ComponentModel;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogBridge.ChatClient;

public partial class Form1 : Form
{
    private TcpClient? _tcpClient;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readCts;
    private bool _connected;
    private bool _intentionalDisconnect;
    private string _currentBand = string.Empty;
    private const int MaxMessages = 500;
    private const int ConnectTimeoutMs = 10000;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public Form1()
    {
        InitializeComponent();
    }

    private async void Form1_Load(object? sender, EventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        await AttemptAutoDetectAsync();
    }

    private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        _intentionalDisconnect = true;
        timerReconnect.Stop();
        timerBandPoll.Stop();
        DisconnectAsync().ConfigureAwait(false);
    }

    #region Auto-Detection

    /// <summary>
    /// Attempts to auto-detect operator callsign and band from N3FJP or N1MM+.
    /// On failure, fields remain blank for manual entry.
    /// </summary>
    private async Task AttemptAutoDetectAsync()
    {
        // Try N3FJP first (TCP on localhost:1100)
        var detected = await TryDetectN3FjpAsync();
        if (detected)
            return;

        // Try N1MM+ UDP broadcast listener (brief listen on port 12060)
        await TryDetectN1MmAsync();
    }

    private async Task<bool> TryDetectN3FjpAsync()
    {
        try
        {
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync("127.0.0.1", 1100);
            if (await Task.WhenAny(connectTask, Task.Delay(2000)) != connectTask)
                return false;

            await connectTask; // Observe any exception

            using var stream = client.GetStream();
            stream.ReadTimeout = 2000;
            stream.WriteTimeout = 2000;

            using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

            // Send a query for current operator info
            // N3FJP API uses angle-bracket commands
            await writer.WriteLineAsync("<command:READFIELDS> <xcall:> <xband:> <xoperator:>");

            // Try to read a response within 2 seconds
            using var cts = new CancellationTokenSource(2000);
            try
            {
                var response = await reader.ReadLineAsync(cts.Token);
                if (!string.IsNullOrEmpty(response))
                {
                    // Parse response for operator and band fields
                    var callsign = ExtractN3FjpField(response, "OPERATOR");
                    var band = ExtractN3FjpField(response, "BAND");

                    if (!string.IsNullOrWhiteSpace(callsign))
                    {
                        txtCallsign.Text = callsign.Trim();
                        if (!string.IsNullOrWhiteSpace(band))
                            txtBand.Text = band.Trim();
                        return true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Timeout reading response
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string ExtractN3FjpField(string response, string fieldName)
    {
        // N3FJP fields are in format <FIELDNAME:value>
        var prefix = $"<{fieldName}:";
        var startIdx = response.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        if (startIdx < 0)
            return string.Empty;

        startIdx += prefix.Length;
        var endIdx = response.IndexOf('>', startIdx);
        if (endIdx < 0)
            return string.Empty;

        return response[startIdx..endIdx];
    }

    private async Task<bool> TryDetectN1MmAsync()
    {
        try
        {
            using var udp = new UdpClient(12060);
            udp.Client.ReceiveTimeout = 2000;

            using var cts = new CancellationTokenSource(2000);
            try
            {
                var result = await udp.ReceiveAsync(cts.Token);
                var xml = Encoding.UTF8.GetString(result.Buffer);

                // Try to parse RadioInfo XML for operator and band
                if (xml.Contains("<RadioInfo", StringComparison.OrdinalIgnoreCase))
                {
                    var callsign = ExtractXmlElement(xml, "StationName");
                    var band = ExtractXmlElement(xml, "Band");

                    if (string.IsNullOrWhiteSpace(callsign))
                        callsign = ExtractXmlElement(xml, "OpCall");

                    if (!string.IsNullOrWhiteSpace(callsign))
                    {
                        txtCallsign.Text = callsign.Trim();
                        if (!string.IsNullOrWhiteSpace(band))
                            txtBand.Text = band.Trim();
                        return true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Timeout
            }

            return false;
        }
        catch
        {
            // Port in use or other error - N1MM+ not broadcasting
            return false;
        }
    }

    private static string ExtractXmlElement(string xml, string element)
    {
        var openTag = $"<{element}>";
        var closeTag = $"</{element}>";
        var startIdx = xml.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
        if (startIdx < 0) return string.Empty;

        startIdx += openTag.Length;
        var endIdx = xml.IndexOf(closeTag, startIdx, StringComparison.OrdinalIgnoreCase);
        if (endIdx < 0) return string.Empty;

        return xml[startIdx..endIdx];
    }

    #endregion

    #region Connection

    private async void BtnConnect_Click(object? sender, EventArgs e)
    {
        if (_connected)
        {
            _intentionalDisconnect = true;
            await DisconnectAsync();
        }
        else
        {
            await ConnectAsync();
        }
    }

    private async Task ConnectAsync()
    {
        var callsign = txtCallsign.Text.Trim();
        var band = txtBand.Text.Trim();
        var host = txtHost.Text.Trim();

        if (string.IsNullOrWhiteSpace(callsign) || string.IsNullOrWhiteSpace(band))
        {
            MessageBox.Show("Both callsign and band are required.", "Validation",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!int.TryParse(txtPort.Text.Trim(), out var port) || port < 1024 || port > 65535)
        {
            MessageBox.Show("Port must be between 1024 and 65535.", "Validation",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            MessageBox.Show("Host is required.", "Validation",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetConnecting();

        try
        {
            _tcpClient = new TcpClient();
            var connectTask = _tcpClient.ConnectAsync(host, port);

            if (await Task.WhenAny(connectTask, Task.Delay(ConnectTimeoutMs)) != connectTask)
            {
                // Timeout
                _tcpClient.Close();
                _tcpClient = null;
                SetDisconnected("Connection timed out");
                return;
            }

            await connectTask; // Observe exception if any

            var stream = _tcpClient.GetStream();
            _reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            _writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

            // Send registration
            var registerMsg = new
            {
                type = "register",
                callsign,
                band
            };
            await _writer.WriteLineAsync(JsonSerializer.Serialize(registerMsg, _jsonOptions));

            // Wait for ack or error
            using var ackCts = new CancellationTokenSource(5000);
            var response = await _reader.ReadLineAsync(ackCts.Token);

            if (response == null)
            {
                throw new IOException("Server closed connection during registration.");
            }

            var responseObj = JsonSerializer.Deserialize<ServerMessage>(response, _jsonOptions);
            if (responseObj?.Type == "error")
            {
                _tcpClient.Close();
                _tcpClient = null;
                SetDisconnected(responseObj.Message ?? "Registration rejected");
                return;
            }

            // Successfully connected
            _connected = true;
            _intentionalDisconnect = false;
            _currentBand = band;
            SetConnected();

            // Start reading messages
            _readCts = new CancellationTokenSource();
            _ = ReadMessagesAsync(_readCts.Token);

            // Start band polling
            timerBandPoll.Start();
        }
        catch (Exception ex)
        {
            CleanupConnection();
            SetDisconnected(ex.Message);
        }
    }

    private async Task DisconnectAsync()
    {
        timerReconnect.Stop();
        timerBandPoll.Stop();
        _readCts?.Cancel();

        if (_connected && _writer != null)
        {
            try
            {
                var disconnectMsg = new { type = "disconnect" };
                await _writer.WriteLineAsync(JsonSerializer.Serialize(disconnectMsg, _jsonOptions));
            }
            catch
            {
                // Ignore send errors during disconnect
            }
        }

        CleanupConnection();
        _connected = false;
        SetDisconnected("Disconnected");
    }

    private void CleanupConnection()
    {
        _readCts?.Cancel();
        _readCts?.Dispose();
        _readCts = null;

        try { _reader?.Dispose(); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _tcpClient?.Close(); } catch { }

        _reader = null;
        _writer = null;
        _tcpClient = null;
    }

    private async Task ReadMessagesAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _reader != null)
            {
                var line = await _reader.ReadLineAsync(ct);
                if (line == null)
                {
                    // Server disconnected
                    break;
                }

                ProcessServerMessage(line);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on intentional disconnect
            return;
        }
        catch (Exception)
        {
            // Connection lost
        }

        if (!_intentionalDisconnect)
        {
            // Connection lost unexpectedly - trigger reconnect
            if (InvokeRequired)
                BeginInvoke(HandleConnectionLost);
            else
                HandleConnectionLost();
        }
    }

    private void HandleConnectionLost()
    {
        _connected = false;
        CleanupConnection();
        timerBandPoll.Stop();
        SetDisconnected("Connection lost - reconnecting...");
        timerReconnect.Start();
    }

    private async void TimerReconnect_Tick(object? sender, EventArgs e)
    {
        timerReconnect.Stop();
        await ConnectAsync();

        // If still not connected after attempt, restart timer
        if (!_connected && !_intentionalDisconnect)
        {
            timerReconnect.Start();
        }
    }

    #endregion

    #region Message Handling

    private void ProcessServerMessage(string json)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => ProcessServerMessage(json));
            return;
        }

        try
        {
            var msg = JsonSerializer.Deserialize<ServerMessage>(json, _jsonOptions);
            if (msg == null) return;

            switch (msg.Type)
            {
                case "chat":
                    DisplayChatMessage(msg);
                    break;
                case "clientJoined":
                    DisplaySystemMessage($"*** {msg.Callsign} joined ({msg.Band}) ***");
                    break;
                case "clientLeft":
                    DisplaySystemMessage($"*** {msg.Callsign} left ***");
                    break;
                case "bandChanged":
                    DisplaySystemMessage($"*** {msg.Callsign} changed to {msg.Band} ***");
                    break;
                case "error":
                    DisplaySystemMessage($"[ERROR] {msg.Message}");
                    break;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed messages
        }
    }

    private void DisplayChatMessage(ServerMessage msg)
    {
        var timestamp = msg.Timestamp ?? DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var prefix = msg.IsPrivate == true ? "[PM] " : "";
        var entry = $"{prefix}[{timestamp}] {msg.Sender} ({msg.Band}): {msg.Content}";

        AddMessageToList(entry);
    }

    private void DisplaySystemMessage(string message)
    {
        AddMessageToList(message);
    }

    private void AddMessageToList(string entry)
    {
        lstMessages.Items.Add(entry);

        // Trim to max messages
        while (lstMessages.Items.Count > MaxMessages)
        {
            lstMessages.Items.RemoveAt(0);
        }

        // Auto-scroll to bottom
        lstMessages.TopIndex = lstMessages.Items.Count - 1;
    }

    #endregion

    #region Sending Messages

    private async void BtnSend_Click(object? sender, EventArgs e)
    {
        await SendMessageAsync();
    }

    private async void TxtMessage_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            await SendMessageAsync();
        }
    }

    private async Task SendMessageAsync()
    {
        var text = txtMessage.Text.Trim();
        if (string.IsNullOrEmpty(text) || !_connected || _writer == null)
            return;

        if (text.Length > 500)
        {
            MessageBox.Show("Message must be 500 characters or fewer.", "Validation",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            // Check for private message prefix: /CALLSIGN message
            if (text.StartsWith('/') && text.Length > 1)
            {
                var spaceIdx = text.IndexOf(' ', 1);
                if (spaceIdx > 1)
                {
                    var targetCallsign = text[1..spaceIdx];
                    var content = text[(spaceIdx + 1)..];

                    if (!string.IsNullOrWhiteSpace(targetCallsign) && !string.IsNullOrWhiteSpace(content))
                    {
                        var privateMsg = new
                        {
                            type = "private",
                            target = targetCallsign,
                            content
                        };
                        await _writer.WriteLineAsync(JsonSerializer.Serialize(privateMsg, _jsonOptions));
                        txtMessage.Clear();
                        return;
                    }
                }
            }

            // Broadcast message
            var msg = new
            {
                type = "message",
                content = text
            };
            await _writer.WriteLineAsync(JsonSerializer.Serialize(msg, _jsonOptions));
            txtMessage.Clear();
        }
        catch (Exception)
        {
            // Connection may have been lost
            HandleConnectionLost();
        }
    }

    #endregion

    #region Band Polling

    private async void TimerBandPoll_Tick(object? sender, EventArgs e)
    {
        if (!_connected || _writer == null)
            return;

        var newBand = await PollBandFromLoggerAsync();
        if (!string.IsNullOrWhiteSpace(newBand) &&
            !string.Equals(newBand, _currentBand, StringComparison.OrdinalIgnoreCase))
        {
            _currentBand = newBand;
            txtBand.Text = newBand;

            try
            {
                var bandUpdate = new
                {
                    type = "bandUpdate",
                    band = newBand
                };
                await _writer.WriteLineAsync(JsonSerializer.Serialize(bandUpdate, _jsonOptions));
            }
            catch
            {
                // Connection issue - will be caught by read loop
            }
        }
    }

    private async Task<string> PollBandFromLoggerAsync()
    {
        // Try N3FJP
        try
        {
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync("127.0.0.1", 1100);
            if (await Task.WhenAny(connectTask, Task.Delay(1000)) == connectTask)
            {
                await connectTask;
                using var stream = client.GetStream();
                stream.ReadTimeout = 1000;
                stream.WriteTimeout = 1000;

                using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
                using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

                await writer.WriteLineAsync("<command:READFIELDS> <xband:>");

                using var cts = new CancellationTokenSource(1000);
                try
                {
                    var response = await reader.ReadLineAsync(cts.Token);
                    if (!string.IsNullOrEmpty(response))
                    {
                        var band = ExtractN3FjpField(response, "BAND");
                        if (!string.IsNullOrWhiteSpace(band))
                            return band.Trim();
                    }
                }
                catch (OperationCanceledException) { }
            }
        }
        catch { }

        // Try N1MM+ UDP (brief listen)
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, 12060));
            udp.Client.ReceiveTimeout = 1000;

            using var cts = new CancellationTokenSource(1000);
            try
            {
                var result = await udp.ReceiveAsync(cts.Token);
                var xml = Encoding.UTF8.GetString(result.Buffer);

                if (xml.Contains("<RadioInfo", StringComparison.OrdinalIgnoreCase))
                {
                    var band = ExtractXmlElement(xml, "Band");
                    if (!string.IsNullOrWhiteSpace(band))
                        return band.Trim();
                }
            }
            catch (OperationCanceledException) { }
        }
        catch { }

        return string.Empty;
    }

    #endregion

    #region UI State

    private void SetConnecting()
    {
        lblStatus.Text = "Connecting...";
        lblStatus.ForeColor = Color.Orange;
        btnConnect.Enabled = false;
        txtCallsign.Enabled = false;
        txtBand.Enabled = false;
        txtHost.Enabled = false;
        txtPort.Enabled = false;
    }

    private void SetConnected()
    {
        lblStatus.Text = "Connected";
        lblStatus.ForeColor = Color.Green;
        btnConnect.Text = "Disconnect";
        btnConnect.Enabled = true;
        txtCallsign.Enabled = false;
        txtBand.Enabled = false;
        txtHost.Enabled = false;
        txtPort.Enabled = false;
        txtMessage.Enabled = true;
        btnSend.Enabled = true;
        timerReconnect.Stop();
        txtMessage.Focus();
    }

    private void SetDisconnected(string statusText)
    {
        lblStatus.Text = statusText;
        lblStatus.ForeColor = Color.Red;
        btnConnect.Text = "Connect";
        btnConnect.Enabled = true;
        txtCallsign.Enabled = true;
        txtBand.Enabled = true;
        txtHost.Enabled = true;
        txtPort.Enabled = true;
        txtMessage.Enabled = false;
        btnSend.Enabled = false;
    }

    #endregion

    #region Protocol DTOs

    private sealed class ServerMessage
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("sender")]
        public string? Sender { get; set; }

        [JsonPropertyName("band")]
        public string? Band { get; set; }

        [JsonPropertyName("timestamp")]
        public string? Timestamp { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("isPrivate")]
        public bool? IsPrivate { get; set; }

        [JsonPropertyName("target")]
        public string? Target { get; set; }

        [JsonPropertyName("callsign")]
        public string? Callsign { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("action")]
        public string? Action { get; set; }
    }

    #endregion
}
