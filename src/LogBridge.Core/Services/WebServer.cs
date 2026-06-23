using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LogBridge.Core.Interfaces;

namespace LogBridge.Core.Services;

/// <summary>
/// Embedded HTTP/WebSocket server for mobile chat access.
/// Serves a responsive HTML/CSS/JS chat interface and bridges WebSocket
/// connections to the ChatServer via its TCP JSON protocol.
/// </summary>
public class WebServer : IWebServer
{
    private HttpListener? _httpListener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private int _chatServerPort;
    private bool _disposed;
    private const int MaxMessageLength = 500;
    private string _chatAppImageBase64 = string.Empty;

    /// <inheritdoc />
    public string ServerUrl { get; private set; } = string.Empty;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <inheritdoc />
    public async Task StartAsync(int port, CancellationToken ct)
    {
        // The ChatServer port is assumed to be 7300 by default
        // We discover it from BridgeConfiguration context.
        // For now, use the convention that chat server is on port - 780 (8080 - 780 = 7300)
        // A better approach: accept chatServerPort as a parameter or configuration.
        _chatServerPort = 7300;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add($"http://+:{port}/");

        try
        {
            _httpListener.Start();
        }
        catch (HttpListenerException)
        {
            // Fallback to localhost only if + prefix fails (requires admin)
            _httpListener = new HttpListener();
            _httpListener.Prefixes.Add($"http://localhost:{port}/");
            _httpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _httpListener.Start();
        }

        var ip = GetLocalIpAddress();
        ServerUrl = $"http://{ip}:{port}";

        LoadChatAppImageBase64();

        _listenTask = AcceptConnectionsAsync(_cts.Token);
    }

    /// <summary>
    /// Starts the web server with an explicit chat server port.
    /// </summary>
    public async Task StartAsync(int port, int chatServerPort, CancellationToken ct)
    {
        _chatServerPort = chatServerPort;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _httpListener = new HttpListener();
        _httpListener.Prefixes.Add($"http://+:{port}/");

        try
        {
            _httpListener.Start();
        }
        catch (HttpListenerException)
        {
            // Fallback to localhost only if + prefix fails (requires admin)
            _httpListener = new HttpListener();
            _httpListener.Prefixes.Add($"http://localhost:{port}/");
            _httpListener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _httpListener.Start();
        }

        var ip = GetLocalIpAddress();
        ServerUrl = $"http://{ip}:{port}";

        LoadChatAppImageBase64();

        _listenTask = AcceptConnectionsAsync(_cts.Token);
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        _cts?.Cancel();
        _httpListener?.Stop();

        if (_listenTask != null)
        {
            try
            {
                await _listenTask;
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }
    }

    private async Task AcceptConnectionsAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var context = await _httpListener!.GetContextAsync();

                if (context.Request.IsWebSocketRequest)
                {
                    _ = HandleWebSocketAsync(context, ct);
                }
                else
                {
                    ServeHttp(context);
                }
            }
            catch (HttpListenerException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // Continue accepting despite individual request errors
            }
        }
    }

    private void ServeHttp(HttpListenerContext context)
    {
        try
        {
            var response = context.Response;
            var html = GetChatHtml();
            var buffer = Encoding.UTF8.GetBytes(html);

            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = buffer.Length;
            response.StatusCode = 200;

            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }
        catch (Exception)
        {
            try { context.Response.Close(); } catch { }
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext httpContext, CancellationToken ct)
    {
        WebSocketContext wsContext;
        try
        {
            wsContext = await httpContext.AcceptWebSocketAsync(null);
        }
        catch (Exception)
        {
            httpContext.Response.StatusCode = 500;
            httpContext.Response.Close();
            return;
        }

        var ws = wsContext.WebSocket;
        TcpClient? tcpClient = null;
        NetworkStream? tcpStream = null;
        StreamReader? tcpReader = null;

        try
        {
            // Wait for registration message from WebSocket client
            var regMessage = await ReceiveWebSocketMessageAsync(ws, ct);
            if (regMessage == null)
            {
                await CloseWebSocketAsync(ws, "No registration received");
                return;
            }

            var regMsg = JsonSerializer.Deserialize<WsProtocolMessage>(regMessage, _jsonOptions);
            if (regMsg?.Type != "register" ||
                string.IsNullOrWhiteSpace(regMsg.Callsign) ||
                string.IsNullOrWhiteSpace(regMsg.Band))
            {
                await SendWebSocketErrorAsync(ws, "Registration requires non-empty callsign and band.", ct);
                await CloseWebSocketAsync(ws, "Invalid registration");
                return;
            }

            // Connect to ChatServer via TCP
            tcpClient = new TcpClient();
            await tcpClient.ConnectAsync(IPAddress.Loopback, _chatServerPort, ct);
            tcpStream = tcpClient.GetStream();
            tcpReader = new StreamReader(tcpStream, Encoding.UTF8, leaveOpen: true);

            // Send registration to ChatServer
            var tcpRegister = JsonSerializer.Serialize(new
            {
                type = "register",
                callsign = regMsg.Callsign.Trim(),
                band = regMsg.Band.Trim()
            }, _jsonOptions);
            await WriteTcpLineAsync(tcpStream, tcpRegister, ct);

            // Read ack or error from ChatServer
            var ackLine = await tcpReader.ReadLineAsync(ct);
            if (ackLine == null)
            {
                await SendWebSocketErrorAsync(ws, "ChatServer connection failed.", ct);
                await CloseWebSocketAsync(ws, "ChatServer rejected");
                return;
            }

            var ackMsg = JsonSerializer.Deserialize<WsProtocolMessage>(ackLine, _jsonOptions);
            if (ackMsg?.Type == "error")
            {
                await SendWebSocketErrorAsync(ws, ackMsg.Message ?? "Registration rejected by ChatServer.", ct);
                await CloseWebSocketAsync(ws, "ChatServer rejected");
                return;
            }

            // Forward the ack to the WebSocket client
            await SendWebSocketTextAsync(ws, ackLine, ct);

            // Send last 200 messages (history) by requesting them
            // The ChatServer doesn't have a "getHistory" command over TCP,
            // so we synthesize history from the IChatServer interface.
            // Since WebServer connects via TCP (like any client), we deliver history
            // by reading the chat messages that the ChatServer already keeps internally.
            // For the web client, we use a direct approach: query history via a special
            // TCP command or embed the history in the initial response.
            // 
            // Actually, looking at the ChatServer protocol, after registration the server
            // sends an ack. We need to send the history ourselves. Since we're bridging,
            // we'll send a special "getHistory" command to ChatServer. But the ChatServer
            // doesn't support that command over TCP.
            //
            // Better approach: The WebServer can access the ChatServer directly if they're
            // in the same process. But for decoupling, let's use a simpler solution:
            // We'll add a "history" command to the WebSocket protocol. The WebServer
            // will serve history from its own perspective - it can call GetRecentMessages
            // on the IChatServer if available. Since we're using TCP protocol connection,
            // let's just not deliver history via TCP (it's not part of the ChatServer TCP
            // protocol). Instead we accept that the web server needs to also know about
            // message history independently, OR we can add a getHistory protocol message.
            //
            // The simplest correct approach: After connecting to ChatServer via TCP,
            // the WebServer has its own way to get history. Since both WebServer and 
            // ChatServer run in the same process, we can accept an IChatServer reference
            // to call GetRecentMessages(). Let's support that via the constructor.

            // For now, history delivery is handled via the _chatServer reference if set
            if (_chatServer != null)
            {
                var history = _chatServer.GetRecentMessages(200);
                foreach (var msg in history)
                {
                    var chatJson = SerializeChatMessage(msg);
                    await SendWebSocketTextAsync(ws, chatJson, ct);
                }
            }

            // Now bridge between WebSocket and TCP in both directions
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var wsToTcp = ForwardWebSocketToTcpAsync(ws, tcpStream, linkedCts.Token);
            var tcpToWs = ForwardTcpToWebSocketAsync(tcpReader, ws, linkedCts.Token);

            // Wait for either direction to finish (client disconnect or server disconnect)
            await Task.WhenAny(wsToTcp, tcpToWs);
            linkedCts.Cancel();

            // Wait for the other task to finish
            try { await Task.WhenAll(wsToTcp, tcpToWs); }
            catch (OperationCanceledException) { }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
        finally
        {
            // Send disconnect to ChatServer if TCP is still connected
            if (tcpClient?.Connected == true && tcpStream != null)
            {
                try
                {
                    var disconnectJson = JsonSerializer.Serialize(new { type = "disconnect" }, _jsonOptions);
                    await WriteTcpLineAsync(tcpStream, disconnectJson, CancellationToken.None);
                }
                catch { }
            }

            tcpReader?.Dispose();
            tcpClient?.Close();

            if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
            {
                try
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Disconnected", CancellationToken.None);
                }
                catch { }
            }
            ws.Dispose();
        }
    }

    private async Task ForwardWebSocketToTcpAsync(WebSocket ws, NetworkStream tcpStream, CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            try
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

                if (result.MessageType == WebSocketMessageType.Close)
                    break;

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var text = Encoding.UTF8.GetString(buffer, 0, result.Count);

                    // Parse the message to check type and validate length
                    var msg = JsonSerializer.Deserialize<WsProtocolMessage>(text, _jsonOptions);
                    if (msg == null) continue;

                    // Handle message length validation for chat messages
                    if (msg.Type == "message" || msg.Type == "private")
                    {
                        if (!string.IsNullOrEmpty(msg.Content) && msg.Content.Length > MaxMessageLength)
                        {
                            await SendWebSocketErrorAsync(ws,
                                $"Message exceeds maximum length of {MaxMessageLength} characters.", ct);
                            continue;
                        }
                    }

                    // Forward to ChatServer via TCP
                    await WriteTcpLineAsync(tcpStream, text, ct);
                }
            }
            catch (WebSocketException) { break; }
            catch (OperationCanceledException) { break; }
            catch (IOException) { break; }
        }
    }

    private async Task ForwardTcpToWebSocketAsync(StreamReader tcpReader, WebSocket ws, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            try
            {
                var line = await tcpReader.ReadLineAsync(ct);
                if (line == null) break; // ChatServer disconnected

                await SendWebSocketTextAsync(ws, line, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (WebSocketException) { break; }
            catch (IOException) { break; }
        }
    }

    private static async Task<string?> ReceiveWebSocketMessageAsync(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[4096];
        try
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Text)
            {
                return Encoding.UTF8.GetString(buffer, 0, result.Count);
            }
        }
        catch { }
        return null;
    }

    private static async Task SendWebSocketTextAsync(WebSocket ws, string text, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
    }

    private static async Task SendWebSocketErrorAsync(WebSocket ws, string message, CancellationToken ct)
    {
        var error = JsonSerializer.Serialize(new { type = "error", message }, _jsonOptions);
        await SendWebSocketTextAsync(ws, error, ct);
    }

    private static async Task CloseWebSocketAsync(WebSocket ws, string reason)
    {
        if (ws.State == WebSocketState.Open)
        {
            try
            {
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, reason, CancellationToken.None);
            }
            catch { }
        }
    }

    private static async Task WriteTcpLineAsync(NetworkStream stream, string json, CancellationToken ct)
    {
        var data = Encoding.UTF8.GetBytes(json + "\n");
        await stream.WriteAsync(data, ct);
        await stream.FlushAsync(ct);
    }

    private static string SerializeChatMessage(Models.ChatMessage message)
    {
        var obj = new
        {
            type = "chat",
            sender = message.SenderCallsign,
            band = message.SenderBand,
            timestamp = message.TimestampUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            content = message.Content,
            isPrivate = message.IsPrivate,
            target = message.TargetCallsign
        };
        return JsonSerializer.Serialize(obj, _jsonOptions);
    }

    // Optional: reference to the ChatServer for history retrieval
    private IChatServer? _chatServer;

    /// <summary>
    /// Sets the chat server reference for message history delivery.
    /// Call this before StartAsync if the ChatServer is in the same process.
    /// </summary>
    public void SetChatServer(IChatServer chatServer)
    {
        _chatServer = chatServer;
    }

    /// <summary>
    /// Loads chatapp.png from the application base directory and converts it to a base64 data URI.
    /// If the file is not found, sets the field to empty string (graceful degradation).
    /// Called once during StartAsync to cache the result for all subsequent page requests.
    /// </summary>
    private void LoadChatAppImageBase64()
    {
        try
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "chatapp.png");
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                var base64 = Convert.ToBase64String(bytes);
                _chatAppImageBase64 = $"data:image/png;base64,{base64}";
            }
            else
            {
                _chatAppImageBase64 = string.Empty;
            }
        }
        catch
        {
            _chatAppImageBase64 = string.Empty;
        }
    }

    /// <summary>
    /// Determines the machine's LAN IPv4 address using the UDP socket trick.
    /// Connects a UDP socket to 8.8.8.8:65530 (no data sent) and reads the local endpoint.
    /// Falls back to "127.0.0.1" if no routable interface is available.
    /// </summary>
    private static string GetLocalIpAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 65530);
            var endpoint = socket.LocalEndPoint as IPEndPoint;
            return endpoint?.Address.ToString() ?? "127.0.0.1";
        }
        catch (SocketException)
        {
            return "127.0.0.1";
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts?.Cancel();
        _httpListener?.Stop();
        _httpListener?.Close();
        _cts?.Dispose();
    }

    /// <summary>
    /// Returns the embedded HTML/CSS/JS for the mobile chat interface.
    /// Injects the cached base64 chatapp.png image into the header when available.
    /// </summary>
    private string GetChatHtml()
    {
        if (string.IsNullOrEmpty(_chatAppImageBase64))
        {
            return ChatHtml.Replace("{{HEADER_IMAGE}}", string.Empty);
        }

        var imgElement = $"<img src=\"{_chatAppImageBase64}\" alt=\"LogBridge\" style=\"max-height:48px;width:auto;margin-bottom:4px;\">";
        return ChatHtml.Replace("{{HEADER_IMAGE}}", imgElement);
    }

    private sealed class WsProtocolMessage
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("callsign")]
        public string? Callsign { get; set; }

        [JsonPropertyName("band")]
        public string? Band { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("target")]
        public string? Target { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }
    }

    #region Embedded HTML

    private const string ChatHtml = @"<!DOCTYPE html>
<html lang=""en"">
<head>
<meta charset=""UTF-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no"">
<title>LogBridge Chat</title>
<style>
*{box-sizing:border-box;margin:0;padding:0}
html,body{height:100%;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;font-size:14px;background:#1a1a2e;color:#e0e0e0}
.container{display:flex;flex-direction:column;height:100%;max-width:768px;margin:0 auto;padding:8px}
.header{text-align:center;padding:8px 0;border-bottom:1px solid #333}
.header h1{font-size:1.2rem;color:#00d4ff}
.status{font-size:0.75rem;margin-top:4px}
.status.connected{color:#4caf50}
.status.disconnected{color:#f44336}
.status.connecting{color:#ff9800}

/* Connection Form */
.connect-form{display:flex;flex-direction:column;gap:12px;padding:20px;margin:auto 0;max-width:320px;align-self:center;width:100%}
.connect-form label{font-size:0.85rem;color:#aaa}
.connect-form input,.connect-form select{width:100%;padding:10px;border:1px solid #444;border-radius:6px;background:#2a2a4a;color:#e0e0e0;font-size:1rem}
.connect-form input:focus,.connect-form select:focus{outline:none;border-color:#00d4ff}
.connect-form button{padding:12px;border:none;border-radius:6px;background:#00d4ff;color:#1a1a2e;font-size:1rem;font-weight:bold;cursor:pointer}
.connect-form button:disabled{opacity:0.5;cursor:not-allowed}
.connect-form .error{color:#f44336;font-size:0.8rem;min-height:1.2em}

/* Chat Area */
.chat-area{display:none;flex-direction:column;flex:1;overflow:hidden}
.chat-area.active{display:flex}
.messages{flex:1;overflow-y:auto;padding:8px;-webkit-overflow-scrolling:touch}
.msg{margin-bottom:8px;padding:6px 8px;border-radius:6px;background:#2a2a4a;word-wrap:break-word}
.msg .meta{font-size:0.7rem;color:#888;margin-bottom:2px}
.msg .meta .callsign{color:#00d4ff;font-weight:bold}
.msg .meta .band{color:#ff9800}
.msg .meta .time{color:#666}
.msg.private{background:#2a3a2a;border-left:3px solid #4caf50}
.msg.private .meta .callsign{color:#4caf50}
.msg.system{background:#3a2a2a;border-left:3px solid #ff9800;font-style:italic;color:#aaa}

/* Input Area */
.input-area{display:flex;gap:6px;padding:8px 0;border-top:1px solid #333}
.input-area input{flex:1;padding:10px;border:1px solid #444;border-radius:6px;background:#2a2a4a;color:#e0e0e0;font-size:1rem}
.input-area input:focus{outline:none;border-color:#00d4ff}
.input-area button{padding:10px 16px;border:none;border-radius:6px;background:#00d4ff;color:#1a1a2e;font-weight:bold;cursor:pointer;white-space:nowrap}
.input-area button:disabled{opacity:0.5;cursor:not-allowed}
.char-count{font-size:0.7rem;color:#666;text-align:right;padding:2px 0}
.char-count.warn{color:#ff9800}
.char-count.over{color:#f44336}

/* Band Update */
.band-bar{display:flex;align-items:center;gap:8px;padding:4px 0;font-size:0.8rem}
.band-bar label{color:#aaa}
.band-bar select,.band-bar input{padding:4px 8px;border:1px solid #444;border-radius:4px;background:#2a2a4a;color:#e0e0e0;font-size:0.8rem}
.band-bar button{padding:4px 10px;border:none;border-radius:4px;background:#444;color:#e0e0e0;cursor:pointer;font-size:0.8rem}

/* Responsive */
@media(max-width:320px){
  .container{padding:4px}
  .msg{padding:4px 6px}
  .input-area input{padding:8px}
}
</style>
</head>
<body>
<div class=""container"">
  <div class=""header"">
    {{HEADER_IMAGE}}
    <h1>LogBridge Chat</h1>
    <div id=""status"" class=""status disconnected"">Disconnected</div>
  </div>

  <!-- Connection Form -->
  <div id=""connectForm"" class=""connect-form"">
    <label for=""callsignInput"">Callsign</label>
    <input type=""text"" id=""callsignInput"" placeholder=""e.g. W1ABC"" maxlength=""12"" autocomplete=""off"" autocapitalize=""characters"">
    <label for=""bandInput"">Band</label>
    <input type=""text"" id=""bandInput"" placeholder=""e.g. 20M"" maxlength=""10"" list=""bandList"" autocomplete=""off"">
    <datalist id=""bandList"">
      <option value=""160M""><option value=""80M""><option value=""40M""><option value=""20M"">
      <option value=""15M""><option value=""10M""><option value=""6M""><option value=""2M""><option value=""70CM"">
    </datalist>
    <div id=""formError"" class=""error""></div>
    <button id=""connectBtn"" onclick=""doConnect()"">Connect</button>
  </div>

  <!-- Chat Area (hidden until connected) -->
  <div id=""chatArea"" class=""chat-area"">
    <div class=""band-bar"">
      <label>Band:</label>
      <input type=""text"" id=""bandUpdate"" maxlength=""10"" list=""bandList2"">
      <datalist id=""bandList2"">
        <option value=""160M""><option value=""80M""><option value=""40M""><option value=""20M"">
        <option value=""15M""><option value=""10M""><option value=""6M""><option value=""2M""><option value=""70CM"">
      </datalist>
      <button onclick=""updateBand()"">Update</button>
    </div>
    <div id=""messages"" class=""messages""></div>
    <div id=""charCount"" class=""char-count"">0 / 500</div>
    <div class=""input-area"">
      <input type=""text"" id=""msgInput"" placeholder=""Type a message... (/callsign for private)"" maxlength=""500"" autocomplete=""off"" disabled>
      <button id=""sendBtn"" onclick=""sendMessage()"" disabled>Send</button>
    </div>
  </div>
</div>

<script>
let ws = null;
let callsign = '';
let band = '';
let reconnectTimer = null;
let isConnected = false;

const statusEl = document.getElementById('status');
const connectForm = document.getElementById('connectForm');
const chatArea = document.getElementById('chatArea');
const messagesEl = document.getElementById('messages');
const msgInput = document.getElementById('msgInput');
const sendBtn = document.getElementById('sendBtn');
const charCount = document.getElementById('charCount');
const formError = document.getElementById('formError');
const bandUpdate = document.getElementById('bandUpdate');

msgInput.addEventListener('input', () => {
  const len = msgInput.value.length;
  charCount.textContent = len + ' / 500';
  charCount.className = 'char-count' + (len > 450 ? (len > 500 ? ' over' : ' warn') : '');
});

msgInput.addEventListener('keydown', (e) => {
  if (e.key === 'Enter' && !e.shiftKey) {
    e.preventDefault();
    sendMessage();
  }
});

function setStatus(text, cls) {
  statusEl.textContent = text;
  statusEl.className = 'status ' + cls;
}

function setInputEnabled(enabled) {
  msgInput.disabled = !enabled;
  sendBtn.disabled = !enabled;
}

function doConnect() {
  const cs = document.getElementById('callsignInput').value.trim();
  const b = document.getElementById('bandInput').value.trim();

  if (!cs) { formError.textContent = 'Callsign is required.'; return; }
  if (!b) { formError.textContent = 'Band is required.'; return; }

  formError.textContent = '';
  callsign = cs;
  band = b;
  bandUpdate.value = band;

  connectForm.style.display = 'none';
  chatArea.classList.add('active');

  connectWebSocket();
}

function connectWebSocket() {
  if (reconnectTimer) { clearTimeout(reconnectTimer); reconnectTimer = null; }

  const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
  const url = proto + '//' + location.host + '/ws';

  setStatus('Connecting...', 'connecting');
  setInputEnabled(false);

  ws = new WebSocket(url);

  ws.onopen = () => {
    // Send registration
    ws.send(JSON.stringify({ type: 'register', callsign: callsign, band: band }));
  };

  ws.onmessage = (event) => {
    try {
      const msg = JSON.parse(event.data);
      handleMessage(msg);
    } catch(e) {}
  };

  ws.onclose = () => {
    isConnected = false;
    setStatus('Disconnected - reconnecting...', 'disconnected');
    setInputEnabled(false);
    reconnectTimer = setTimeout(connectWebSocket, 5000);
  };

  ws.onerror = () => {
    // onclose will fire after this
  };
}

function handleMessage(msg) {
  switch(msg.type) {
    case 'ack':
      isConnected = true;
      setStatus('Connected as ' + callsign, 'connected');
      setInputEnabled(true);
      msgInput.focus();
      break;

    case 'error':
      addSystemMessage('Error: ' + (msg.message || 'Unknown error'));
      break;

    case 'chat':
      addChatMessage(msg);
      break;

    case 'clientJoined':
      addSystemMessage(msg.callsign + ' joined (' + msg.band + ')');
      break;

    case 'clientLeft':
      addSystemMessage(msg.callsign + ' left');
      break;

    case 'bandChanged':
      addSystemMessage(msg.callsign + ' changed to ' + msg.band);
      break;
  }
}

function addChatMessage(msg) {
  const div = document.createElement('div');
  div.className = 'msg' + (msg.isPrivate ? ' private' : '');

  const time = msg.timestamp ? new Date(msg.timestamp).toLocaleTimeString([], {hour:'2-digit',minute:'2-digit'}) : '';
  const targetInfo = msg.isPrivate ? ' → ' + (msg.target || 'you') : '';

  div.innerHTML = '<div class=""meta""><span class=""callsign"">' + escHtml(msg.sender) + '</span> <span class=""band"">[' + escHtml(msg.band) + ']</span>' + targetInfo + ' <span class=""time"">' + time + '</span></div><div>' + escHtml(msg.content) + '</div>';
  messagesEl.appendChild(div);
  messagesEl.scrollTop = messagesEl.scrollHeight;
}

function addSystemMessage(text) {
  const div = document.createElement('div');
  div.className = 'msg system';
  div.textContent = text;
  messagesEl.appendChild(div);
  messagesEl.scrollTop = messagesEl.scrollHeight;
}

function sendMessage() {
  if (!isConnected || !ws || ws.readyState !== WebSocket.OPEN) return;

  const text = msgInput.value.trim();
  if (!text) return;

  if (text.length > 500) {
    addSystemMessage('Error: Message exceeds 500 character limit.');
    return;
  }

  // Check for private message syntax: /callsign message
  const pmMatch = text.match(/^\/(\S+)\s(.+)/);
  if (pmMatch) {
    ws.send(JSON.stringify({ type: 'private', target: pmMatch[1], content: pmMatch[2] }));
  } else {
    ws.send(JSON.stringify({ type: 'message', content: text }));
  }

  msgInput.value = '';
  charCount.textContent = '0 / 500';
  charCount.className = 'char-count';
}

function updateBand() {
  const newBand = bandUpdate.value.trim();
  if (!newBand) return;
  if (!isConnected || !ws || ws.readyState !== WebSocket.OPEN) return;

  band = newBand;
  ws.send(JSON.stringify({ type: 'bandUpdate', band: newBand }));
}

function escHtml(s) {
  const d = document.createElement('div');
  d.textContent = s || '';
  return d.innerHTML;
}
</script>
</body>
</html>";

    #endregion
}
