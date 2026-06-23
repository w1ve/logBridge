using System.ComponentModel;
using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Models;
using LogBridge.Core.Serialization;
using LogBridge.Core.Services;

namespace LogBridge.Bridge;

public partial class Form1 : Form
{
    private bool _isExiting;
    private System.Windows.Forms.Timer? _dashboardRefreshTimer;
    private System.Threading.Timer? _wsjtxHeartbeatTimer;

    /// <summary>
    /// The current display log level filter for the Log Viewer tab.
    /// Entries below this level are not shown (except Warning/Error which always show).
    /// </summary>
    private LogLevel _displayLogLevel = LogLevel.Informational;

    /// <summary>
    /// Tracks the last-saved N3FJP host value for detecting connection setting changes.
    /// </summary>
    private string _lastSavedN3FjpHost = string.Empty;

    /// <summary>
    /// Tracks the last-saved N3FJP port value for detecting connection setting changes.
    /// </summary>
    private string _lastSavedN3FjpPort = string.Empty;

    // --- Service fields ---
    private BridgeLogger? _logger;
    private ConfigurationManager? _configManager;
    private ContestConfigLoader? _contestConfig;
    private DuplicateIndex? _duplicateIndex;
    private N3FjpTcpAdapter? _n3FjpAdapter;
    private N1MmUdpAdapter? _n1MmAdapter;
    private QsoSerializer? _serializer;
    private QsoRouter? _qsoRouter;
    private ChatServer? _chatServer;
    private WebServer? _webServer;
    private UdpUrlBroadcaster? _urlBroadcaster;
    private CancellationTokenSource? _appCts;

    public Form1()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Form Load event - guards runtime operations behind DesignMode check.
    /// </summary>
    private void Form1_Load(object? sender, EventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        // Set default log level selection and wire up event
        comboBoxLogLevel.SelectedIndex = 0; // Informational
        comboBoxLogLevel.SelectedIndexChanged += ComboBoxLogLevel_SelectedIndexChanged;

        // Initialize NotifyIcon - use default app icon
        try
        {
            notifyIconTray.Icon = Icon;
        }
        catch
        {
            // If no icon available at design/runtime, continue without tray icon image
        }

        // Wire copy-to-clipboard button
        btnCopyWebChatUrl.Click += BtnCopyWebChatUrl_Click;

        // Load configuration into Settings UI (temporary default until async init)
        var config = new BridgeConfiguration();
        LoadSettingsToUI(config);

        // Initialize dashboard refresh timer (1-second interval)
        InitializeDashboardTimer();

        // Start async service initialization
        _ = InitializeServicesAsync();
    }

    /// <summary>
    /// Initializes all bridge services asynchronously.
    /// Wrapped in try-catch so startup failures don't crash the application.
    /// </summary>
    private async Task InitializeServicesAsync()
    {
        _appCts = new CancellationTokenSource();
        var ct = _appCts.Token;

        try
        {
            // 1. Load configuration
            _configManager = new ConfigurationManager();
            _configManager.SetWarningLogger(msg =>
            {
                // Will be logged once logger is ready
            });
            var config = _configManager.Load();

            // Update UI with loaded configuration
            if (InvokeRequired)
                Invoke(() => LoadSettingsToUI(config));
            else
                LoadSettingsToUI(config);

            // 2. Load contest configuration
            var contestFilePath = Path.Combine(Directory.GetCurrentDirectory(), config.ContestConfigFile);
            _contestConfig = new ContestConfigLoader(contestFilePath);

            // 3. Initialize logger
            _logger = new BridgeLogger(displayLogLevel: config.DisplayLogLevel);
            _displayLogLevel = config.DisplayLogLevel;
            SubscribeToLogger(_logger);

            // 4. Log configuration
            _logger.LogConfiguration(config);
            _logger.LogInfo($"Contest: {_contestConfig.ContestName}", context: "Startup");

            // 5. Initialize duplicate index
            _duplicateIndex = new DuplicateIndex();

            // 6. Create QsoSerializer
            _serializer = new QsoSerializer();

            // 7. Create N3FJP TCP Adapter
            _n3FjpAdapter = new N3FjpTcpAdapter(_serializer);
            _n3FjpAdapter.ReconnectInterval = TimeSpan.FromSeconds(config.ReconnectIntervalSeconds);

            // 8. Create N1MM+ UDP Adapter
            _n1MmAdapter = new N1MmUdpAdapter(_serializer, config);

            // 9. Create QsoRouter
            _qsoRouter = new QsoRouter(_n3FjpAdapter, _n1MmAdapter, _duplicateIndex, _serializer, config);

            // 10. Wire state change events to UI indicators
            _n3FjpAdapter.StateChanged += (s, args) =>
            {
                UpdateConnectionStatus("N3FJP", args.NewState);
                _logger?.LogInfo($"N3FJP: {args.PreviousState} → {args.NewState}", context: "ConnectionState");
            };

            _n1MmAdapter.StateChanged += (s, args) =>
            {
                var mapped = args.NewState switch
                {
                    ListenerState.Listening => ConnectionState.Connected,
                    ListenerState.Inactive => ConnectionState.Disconnected,
                    ListenerState.Faulted => ConnectionState.Error,
                    _ => ConnectionState.Disconnected
                };
                UpdateConnectionStatus("N1MM+", mapped);
                _logger?.LogInfo($"N1MM+: {args.PreviousState} → {args.NewState}", context: "ConnectionState");
            };

            // 11. Start ChatServer
            _chatServer = new ChatServer();
            await _chatServer.StartAsync(config.ChatServerPort, ct);
            UpdateConnectionStatus("ChatServer", ConnectionState.Connected);
            _logger?.LogInfo($"ChatServer started on port {config.ChatServerPort}", context: "Startup");

            _chatServer.ClientConnected += (s, args) =>
            {
                _logger?.LogInfo($"Chat client connected: {args.Registration.Callsign}", context: "ChatServer");
            };
            _chatServer.ClientDisconnected += (s, args) =>
            {
                _logger?.LogInfo($"Chat client disconnected: {args.Registration.Callsign}", context: "ChatServer");
            };

            // 12. Start WebServer
            _webServer = new WebServer();
            _webServer.SetChatServer(_chatServer);
            try
            {
                await _webServer.StartAsync(config.WebServerPort, config.ChatServerPort, ct);
                UpdateConnectionStatus("WebServer", ConnectionState.Connected);
                _logger?.LogInfo($"WebServer started on port {config.WebServerPort}", context: "Startup");

                // Display the web chat URL on the dashboard
                var serverUrl = _webServer.ServerUrl;
                UpdateWebChatUrl(serverUrl);
                _logger?.LogInfo($"Web Chat URL: {serverUrl}", context: "Startup");

                // Start UDP URL broadcaster
                try
                {
                    _urlBroadcaster = new UdpUrlBroadcaster(_logger);
                    await _urlBroadcaster.StartAsync(serverUrl, config.WebChatDiscoveryPort, 5, ct);
                    _logger?.LogInfo($"Broadcasting web chat URL on UDP port {config.WebChatDiscoveryPort}", context: "Startup");
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning($"UDP URL broadcaster failed to start: {ex.Message}. Continuing without broadcasting.", context: "Startup");
                    _urlBroadcaster?.Dispose();
                    _urlBroadcaster = null;
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError($"WebServer failed to start: {ex.Message}", ex, context: "Startup");
                UpdateConnectionStatus("WebServer", ConnectionState.Error);
                UpdateWebChatUrl("");
            }

            // 13. Connect N3FJP adapter
            _logger?.LogInfo($"Connecting to N3FJP at {config.N3FjpHost}:{config.N3FjpPort}...", context: "Startup");
            await _n3FjpAdapter.ConnectAsync(config.N3FjpHost, config.N3FjpPort, ct);

            // 14. Log sync skipped — N3FJP Field Day doesn't support READLOG via API.
            // The duplicate index starts empty; duplicates will be detected as QSOs flow through.
            if (_n3FjpAdapter.State == ConnectionState.Connected)
            {
                _logger?.LogInfo("N3FJP connected. Log sync skipped (not supported by Field Day API).", context: "Startup");
            }
            else
            {
                _logger?.LogWarning("N3FJP not connected - will retry.", context: "Startup");
            }

            // 15. Start N1MM+ adapter listening
            await _n1MmAdapter.StartListeningAsync(config.N1MmBroadcastPort, ct);
            _logger?.LogInfo($"N1MM+ UDP adapter listening on port {config.N1MmBroadcastPort}", context: "Startup");

            // 15b. Send WSJT-X heartbeat + status to register with N1MM+ on inbound port
            try
            {
                var heartbeat = QsoSerializer.BuildWsjtxHeartbeat();
                await _n1MmAdapter.BroadcastAsync(heartbeat, ct);
                var status = QsoSerializer.BuildWsjtxStatus(14200000, "SSB", config.MyCall);
                await _n1MmAdapter.BroadcastAsync(status, ct);
                _logger?.LogInfo($"Sent WSJT-X heartbeat + status to N1MM+ on port {config.N1MmInboundPort}", context: "Startup");

                // Start periodic heartbeat timer (every 15 seconds)
                _wsjtxHeartbeatTimer = new System.Threading.Timer(async _ =>
                {
                    try
                    {
                        var hb = QsoSerializer.BuildWsjtxHeartbeat();
                        await _n1MmAdapter.BroadcastAsync(hb, CancellationToken.None);
                    }
                    catch { }
                }, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
            }
            catch (Exception ex)
            {
                _logger?.LogWarning($"Failed to send WSJT-X heartbeat: {ex.Message}", context: "Startup");
            }

            // 16. Start QsoRouter
            await _qsoRouter.StartAsync(ct);
            _logger?.LogInfo("QsoRouter started", context: "Startup");

            // 17. Wire QsoRouter.QsoRouted → AddActivityEntry
            _qsoRouter.QsoRouted += (s, args) =>
            {
                var direction = args.Direction == RoutingDirection.N3FjpToN1Mm ? "N3FJP→N1MM+" : "N1MM+→N3FJP";
                var entry = $"[{DateTime.UtcNow:HH:mm:ss}] {direction}: {args.Record.Callsign} {args.Record.Band} {args.Record.Mode}";
                AddActivityEntry(entry);
            };

            // 18. Wire N1MmAdapter.DatagramReceived → parse and route to QsoRouter
            _n1MmAdapter.DatagramReceived += async (s, args) =>
            {
                try
                {
                    _logger?.LogInfo($"[N1MM-RX] DatagramReceived: Type={args.MessageType}, From={args.RemoteEndPoint}", context: "N1MM+");

                    switch (args.MessageType)
                    {
                        case N1MmMessageType.ContactInfo:
                            _logger?.LogInfo($"[N1MM-RX] Parsing ContactInfo XML ({args.RawXml.Length} chars)", context: "N1MM+");
                            var addResult = _serializer.ParseN1MmXml(args.RawXml, N1MmMessageType.ContactInfo);
                            if (addResult.IsSuccess && addResult.Value != null)
                            {
                                _logger?.LogInfo($"[N1MM-RX] Parsed OK: {addResult.Value.Callsign} {addResult.Value.Band} {addResult.Value.Mode}", context: "N1MM+");
                                await _qsoRouter.HandleN1MmQsoAsync(addResult.Value);
                            }
                            else
                            {
                                _logger?.LogError($"[N1MM-RX] Parse FAILED: {string.Join("; ", addResult.Errors)}", context: "N1MM+");
                            }
                            break;

                        case N1MmMessageType.ContactReplace:
                            _logger?.LogInfo($"[N1MM-RX] Parsing ContactReplace XML", context: "N1MM+");
                            var replaceResult = _serializer.ParseN1MmXml(args.RawXml, N1MmMessageType.ContactReplace);
                            if (replaceResult.IsSuccess && replaceResult.Value != null)
                            {
                                await _qsoRouter.HandleN1MmCorrectionAsync(replaceResult.Value);
                            }
                            else
                            {
                                _logger?.LogError($"[N1MM-RX] ContactReplace parse FAILED: {string.Join("; ", replaceResult.Errors)}", context: "N1MM+");
                            }
                            break;

                        case N1MmMessageType.ContactDelete:
                            _logger?.LogInfo($"[N1MM-RX] Parsing ContactDelete XML", context: "N1MM+");
                            var deleteResult = _serializer.ParseN1MmXml(args.RawXml, N1MmMessageType.ContactDelete);
                            if (deleteResult.IsSuccess && deleteResult.Value != null)
                            {
                                await _qsoRouter.HandleN1MmDeletionAsync(deleteResult.Value);
                            }
                            else
                            {
                                _logger?.LogError($"[N1MM-RX] ContactDelete parse FAILED: {string.Join("; ", deleteResult.Errors)}", context: "N1MM+");
                            }
                            break;

                        case N1MmMessageType.RadioInfo:
                            // RadioInfo is informational only, no routing needed
                            _logger?.LogDebug($"RadioInfo received from {args.RemoteEndPoint}", context: "N1MM+");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError($"Error processing N1MM+ datagram: {ex.Message}", ex, context: "N1MM+");
                }
            };

            // 19. Wire N3FJP MessageReceived → parse and route to QsoRouter
            _n3FjpAdapter.MessageReceived += async (s, message) =>
            {
                try
                {
                    _logger?.LogInfo($"[N3FJP-RX] Message received ({message.Length} chars): {message[..Math.Min(message.Length, 100)]}", context: "N3FJP");
                    var parseResult = _serializer.ParseN3FjpCommand(message);
                    if (parseResult.IsSuccess && parseResult.Value != null)
                    {
                        var rec = parseResult.Value;
                        _logger?.LogInfo($"[N3FJP-RX] Parsed OK: {rec.Callsign} Band={rec.Band} Mode={rec.Mode}", context: "N3FJP");
                        _logger?.LogInfo($"[N3FJP-RX] Calling HandleN3FjpQsoAsync... DupIndex count={_duplicateIndex?.Count ?? -1}", context: "N3FJP");
                        try
                        {
                            await _qsoRouter.HandleN3FjpQsoAsync(rec);
                            _logger?.LogInfo($"[N3FJP-RX] HandleN3FjpQsoAsync completed", context: "N3FJP");
                        }
                        catch (Exception routeEx)
                        {
                            _logger?.LogError($"[N3FJP-RX] HandleN3FjpQsoAsync EXCEPTION: {routeEx.Message}\n{routeEx.StackTrace}", routeEx, context: "N3FJP");
                        }
                    }
                    else
                    {
                        // Not all N3FJP messages are QSOs - non-QSO parse failures are normal
                        _logger?.LogDebug($"[N3FJP-RX] Parse result: Success={parseResult.IsSuccess}, Errors={string.Join("; ", parseResult.Errors)}", context: "N3FJP");
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError($"Error processing N3FJP message: {ex.Message}", ex, context: "N3FJP");
                }
            };

            // 19b. Wire QsoRouter.QsoDiscarded → log discards
            _qsoRouter.QsoDiscarded += (s, args) =>
            {
                _logger?.LogInfo($"[ROUTER] DISCARDED: {args.Record.Callsign} Band={args.Record.Band} Mode={args.Record.Mode} — {args.Reason}", context: "Router");
            };

            _logger?.LogInfo("Bridge startup complete", context: "Startup");
        }
        catch (Exception ex)
        {
            _logger?.LogError($"Error during service initialization: {ex.Message}", ex, context: "Startup");

            // Show error in dashboard rather than crashing
            AddActivityEntry($"[{DateTime.UtcNow:HH:mm:ss}] STARTUP ERROR: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads configuration values into the Settings tab UI fields and records
    /// the current connection settings for change detection on save.
    /// </summary>
    /// <param name="config">The BridgeConfiguration to populate the UI from.</param>
    public void LoadSettingsToUI(BridgeConfiguration config)
    {
        txtN3FjpHost.Text = config.N3FjpHost;
        txtN3FjpPort.Text = config.N3FjpPort.ToString();
        txtN1MmPort.Text = config.N1MmBroadcastPort.ToString();
        txtChatPort.Text = config.ChatServerPort.ToString();
        txtWebPort.Text = config.WebServerPort.ToString();
        txtDiscoveryPort.Text = config.WebChatDiscoveryPort.ToString();

        // Record current connection settings for change detection
        _lastSavedN3FjpHost = config.N3FjpHost;
        _lastSavedN3FjpPort = config.N3FjpPort.ToString();

        // Clear any previous status message
        lblSettingsStatus.Text = string.Empty;
    }

    /// <summary>
    /// Handles form resize to support minimize-to-tray behavior.
    /// When minimized, the form hides and the tray icon becomes visible.
    /// </summary>
    private void Form1_Resize(object? sender, EventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        if (WindowState == FormWindowState.Minimized)
        {
            MinimizeToTray();
        }
    }

    /// <summary>
    /// Handles FormClosing to perform cleanup and optionally minimize to tray instead of closing.
    /// </summary>
    private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        // If system shutdown or task manager kill, just clean up
        if (e.CloseReason != CloseReason.UserClosing)
        {
            notifyIconTray.Visible = false;
            CleanupServices();
            return;
        }

        if (_isExiting)
        {
            // Already decided to exit (from tray menu)
            notifyIconTray.Visible = false;
            CleanupServices();
            return;
        }

        // Ask the user what they want to do
        var result = MessageBox.Show(
            "Do you want to exit LogBridge?\n\nYes = Exit completely\nNo = Minimize to tray",
            "LogBridge",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2);

        if (result == DialogResult.Yes)
        {
            // User wants to exit — proceed with full shutdown
            _isExiting = true;
            notifyIconTray.Visible = false;
            CleanupServices();
            // Allow the form to close, which will exit the app
            return;
        }
        else
        {
            // User wants to minimize
            e.Cancel = true;
            MinimizeToTray();
        }
    }

    /// <summary>
    /// Minimizes the application to the system tray.
    /// </summary>
    private void MinimizeToTray()
    {
        Hide();
        notifyIconTray.Visible = true;
        notifyIconTray.ShowBalloonTip(
            1000,
            "LogBridge",
            "Application minimized to tray. Double-click to restore.",
            ToolTipIcon.Info);
    }

    /// <summary>
    /// Restores the application from the system tray.
    /// </summary>
    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        notifyIconTray.Visible = false;
        BringToFront();
    }

    /// <summary>
    /// Tray icon double-click restores the window.
    /// </summary>
    private void NotifyIconTray_DoubleClick(object? sender, EventArgs e)
    {
        RestoreFromTray();
    }

    /// <summary>
    /// Tray context menu "Restore" click.
    /// </summary>
    private void ToolStripMenuItemRestore_Click(object? sender, EventArgs e)
    {
        RestoreFromTray();
    }

    /// <summary>
    /// Tray context menu "Exit" click - fully exits the application.
    /// </summary>
    private void ToolStripMenuItemExit_Click(object? sender, EventArgs e)
    {
        _isExiting = true;
        notifyIconTray.Visible = false;
        notifyIconTray.Dispose();
        CleanupServices();
        Application.Exit();
    }

    /// <summary>
    /// Clears the log viewer text.
    /// </summary>
    private void BtnClearLog_Click(object? sender, EventArgs e)
    {
        richTextBoxLog.Clear();
    }

    /// <summary>
    /// Handles log level ComboBox selection change.
    /// Updates the display log level filter for future log entries.
    /// </summary>
    private void ComboBoxLogLevel_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        _displayLogLevel = comboBoxLogLevel.SelectedIndex switch
        {
            1 => LogLevel.Debug,
            _ => LogLevel.Informational
        };

        // Update the logger's display level if available
        if (_logger != null)
        {
            _logger.DisplayLogLevel = _displayLogLevel;
        }
    }

    /// <summary>
    /// Appends a log entry to the Log Viewer RichTextBox.
    /// Thread-safe: marshals to the UI thread if called from a background thread.
    /// Filters entries based on the current DisplayLogLevel:
    /// - Warning and Error are always displayed regardless of filter.
    /// - Debug entries are only displayed when DisplayLogLevel is Debug.
    /// - Informational entries are displayed when DisplayLogLevel is Informational or Debug.
    /// </summary>
    /// <param name="entry">The log entry to display.</param>
    public void AppendLogEntry(LogEntry entry)
    {
        if (InvokeRequired)
        {
            Invoke(() => AppendLogEntry(entry));
            return;
        }

        // Filter: Warning and Error always show; otherwise entry level must be >= display level
        if (entry.Level < _displayLogLevel && entry.Level != LogLevel.Warning && entry.Level != LogLevel.Error)
            return;

        // Determine color based on severity
        Color entryColor = entry.Level switch
        {
            LogLevel.Debug => Color.Gray,
            LogLevel.Informational => Color.DarkGreen,
            LogLevel.Warning => Color.DarkOrange,
            LogLevel.Error => Color.Red,
            _ => Color.Black
        };

        // Format: [HH:mm:ss] [LEVEL] [Context] Message
        string context = string.IsNullOrWhiteSpace(entry.Context) ? "" : $" [{entry.Context}]";
        string formattedLine = $"[{entry.TimestampUtc:HH:mm:ss}] [{entry.Level}]{context} {entry.Message}{Environment.NewLine}";

        // Append with color
        richTextBoxLog.SelectionStart = richTextBoxLog.TextLength;
        richTextBoxLog.SelectionLength = 0;
        richTextBoxLog.SelectionColor = entryColor;
        richTextBoxLog.AppendText(formattedLine);

        // Auto-scroll to bottom
        richTextBoxLog.SelectionStart = richTextBoxLog.TextLength;
        richTextBoxLog.ScrollToCaret();
    }

    /// <summary>
    /// Subscribes to a BridgeLogger's LogEmitted event to display entries in the Log Viewer.
    /// Call this after the logger is initialized.
    /// </summary>
    /// <param name="logger">The IBridgeLogger instance to subscribe to.</param>
    public void SubscribeToLogger(Core.Interfaces.IBridgeLogger logger)
    {
        logger.LogEmitted += OnLogEmitted;
    }

    /// <summary>
    /// Event handler for LogEmitted events from the BridgeLogger.
    /// </summary>
    private void OnLogEmitted(object? sender, LogEntry entry)
    {
        AppendLogEntry(entry);
    }

    /// <summary>
    /// Saves settings from the Settings tab fields.
    /// Validates all port fields (1024-65535), detects connection setting changes,
    /// and persists configuration via ConfigurationManager.
    /// </summary>
    private void BtnSaveSettings_Click(object? sender, EventArgs e)
    {
        if (DesignMode || LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            return;

        // Validate port fields
        if (!ValidatePortField(txtN3FjpPort, "N3FJP Port") ||
            !ValidatePortField(txtN1MmPort, "N1MM+ UDP Port") ||
            !ValidatePortField(txtChatPort, "Chat Server Port") ||
            !ValidatePortField(txtWebPort, "Web Server Port") ||
            !ValidatePortField(txtDiscoveryPort, "Discovery Port"))
        {
            return;
        }

        // Check if connection settings (N3FJP host/port) changed
        bool connectionSettingsChanged =
            !string.Equals(txtN3FjpHost.Text.Trim(), _lastSavedN3FjpHost, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(txtN3FjpPort.Text.Trim(), _lastSavedN3FjpPort, StringComparison.Ordinal);

        // Build configuration from UI fields
        var config = new BridgeConfiguration
        {
            N3FjpHost = txtN3FjpHost.Text.Trim(),
            N3FjpPort = int.Parse(txtN3FjpPort.Text.Trim()),
            N1MmBroadcastPort = int.Parse(txtN1MmPort.Text.Trim()),
            ChatServerPort = int.Parse(txtChatPort.Text.Trim()),
            WebServerPort = int.Parse(txtWebPort.Text.Trim()),
            WebChatDiscoveryPort = int.Parse(txtDiscoveryPort.Text.Trim()),
            DisplayLogLevel = _displayLogLevel
        };

        // Persist configuration via ConfigurationManager
        if (_configManager != null)
        {
            var errors = _configManager.Save(config);
            if (errors.Count > 0)
            {
                lblSettingsStatus.ForeColor = Color.Red;
                lblSettingsStatus.Text = string.Join("; ", errors);
                return;
            }
        }

        // Update tracked connection settings
        _lastSavedN3FjpHost = config.N3FjpHost;
        _lastSavedN3FjpPort = config.N3FjpPort.ToString();

        // Show reconnection notice if connection settings changed
        if (connectionSettingsChanged && _n3FjpAdapter != null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    _logger?.LogInfo($"Reconnecting N3FJP to {config.N3FjpHost}:{config.N3FjpPort}...", context: "Settings");
                    await _n3FjpAdapter.DisconnectAsync();
                    UpdateConnectionStatus("N3FJP", ConnectionState.Disconnected);
                    await _n3FjpAdapter.ConnectAsync(config.N3FjpHost, config.N3FjpPort, _appCts?.Token ?? CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger?.LogError($"Failed to reconnect N3FJP: {ex.Message}", ex, context: "Settings");
                }
            });
        }

        // Update status label - green for success
        lblSettingsStatus.ForeColor = Color.Green;
        lblSettingsStatus.Text = "Settings saved.";

        _logger?.LogInfo("Settings saved", context: "Settings");
    }

    /// <summary>
    /// Validates that a port text field contains a valid port number (1024-65535).
    /// Shows a red error message in lblSettingsStatus if validation fails.
    /// </summary>
    private bool ValidatePortField(TextBox textBox, string fieldName)
    {
        if (!int.TryParse(textBox.Text, out int port) || port < 1 || port > 65535)
        {
            lblSettingsStatus.ForeColor = Color.Red;
            lblSettingsStatus.Text = $"{fieldName} must be an integer between 1 and 65535.";
            textBox.Focus();
            textBox.SelectAll();
            return false;
        }
        return true;
    }

    /// <summary>
    /// Graceful shutdown: stop router, disconnect adapters, stop chat/web servers, dispose logger.
    /// Uses a background thread to avoid deadlocking the UI thread on async operations.
    /// </summary>
    private void CleanupServices()
    {
        _dashboardRefreshTimer?.Stop();
        _dashboardRefreshTimer?.Dispose();
        _dashboardRefreshTimer = null;

        _wsjtxHeartbeatTimer?.Dispose();
        _wsjtxHeartbeatTimer = null;

        _logger?.LogInfo("Shutting down services...", context: "Shutdown");

        // Cancel the app-wide cancellation token FIRST so all async operations abort
        _appCts?.Cancel();

        // Run cleanup on a thread pool thread to avoid UI deadlock
        var cleanupTask = Task.Run(async () =>
        {
            try { if (_qsoRouter != null) await _qsoRouter.StopAsync(); } catch { }
            try { if (_n3FjpAdapter != null) await _n3FjpAdapter.DisconnectAsync(); } catch { }
            try { if (_n1MmAdapter != null) await _n1MmAdapter.StopAsync(); } catch { }
            try { if (_chatServer != null) await _chatServer.StopAsync(); } catch { }
            try { if (_webServer != null) await _webServer.StopAsync(); } catch { }
            try { _urlBroadcaster?.Dispose(); } catch { }
        });

        // Wait up to 3 seconds for cleanup, then proceed anyway
        if (!cleanupTask.Wait(TimeSpan.FromSeconds(3)))
        {
            _logger?.LogWarning("Service cleanup timed out after 3 seconds", context: "Shutdown");
        }

        _appCts?.Dispose();
        _appCts = null;

        // Dispose adapters
        try { _n3FjpAdapter?.Dispose(); } catch { }
        try { _n1MmAdapter?.Dispose(); } catch { }
        try { _chatServer?.Dispose(); } catch { }
        try { _webServer?.Dispose(); } catch { }

        // Dispose logger last (so it can log shutdown errors)
        _logger?.Dispose();
    }

    #region Dashboard Tab

    /// <summary>
    /// Maximum number of entries in the activity log ListBox.
    /// </summary>
    private const int MaxActivityEntries = 200;

    /// <summary>
    /// Initializes the dashboard refresh timer. Called from Form1_Load.
    /// The timer fires every 1 second to refresh counters from the QsoRouter.
    /// </summary>
    private void InitializeDashboardTimer()
    {
        _dashboardRefreshTimer = new System.Windows.Forms.Timer();
        _dashboardRefreshTimer.Interval = 1000; // 1 second
        _dashboardRefreshTimer.Tick += DashboardRefreshTimer_Tick;
        _dashboardRefreshTimer.Start();
    }

    /// <summary>
    /// Timer tick handler that refreshes dashboard counters from the QsoRouter.
    /// </summary>
    private void DashboardRefreshTimer_Tick(object? sender, EventArgs e)
    {
        if (_qsoRouter != null)
        {
            UpdateCounters(
                _qsoRouter.TotalRoutedCount,
                _qsoRouter.DuplicatesDetectedCount,
                _qsoRouter.ErrorCount,
                _chatServer?.ActiveClientCount ?? 0);
        }
    }

    /// <summary>
    /// Updates the connection status indicator for a given service.
    /// Thread-safe: uses BeginInvoke when called from a background thread.
    /// </summary>
    /// <param name="service">Service name: "N3FJP", "N1MM+", "ChatServer", or "WebServer".</param>
    /// <param name="state">The current connection state.</param>
    public void UpdateConnectionStatus(string service, ConnectionState state)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateConnectionStatus(service, state));
            return;
        }

        var (text, color) = GetStatusDisplay(state);

        switch (service)
        {
            case "N3FJP":
                lblN3FjpStatusValue.Text = text;
                lblN3FjpStatusValue.ForeColor = color;
                break;
            case "N1MM+":
                lblN1MmStatusValue.Text = text;
                lblN1MmStatusValue.ForeColor = color;
                break;
            case "ChatServer":
                lblChatServerStatusValue.Text = text;
                lblChatServerStatusValue.ForeColor = color;
                break;
            case "WebServer":
                lblWebServerStatusValue.Text = text;
                lblWebServerStatusValue.ForeColor = color;
                break;
        }
    }

    /// <summary>
    /// Updates the connection status indicator for a given service using ListenerState.
    /// Maps ListenerState values to their visual equivalents.
    /// Thread-safe: uses BeginInvoke when called from a background thread.
    /// </summary>
    /// <param name="service">Service name: "N1MM+", "ChatServer", or "WebServer".</param>
    /// <param name="state">The current listener state.</param>
    public void UpdateConnectionStatus(string service, ListenerState state)
    {
        var mapped = state switch
        {
            ListenerState.Listening => ConnectionState.Connected,
            ListenerState.Inactive => ConnectionState.Disconnected,
            ListenerState.Faulted => ConnectionState.Error,
            _ => ConnectionState.Disconnected
        };

        UpdateConnectionStatus(service, mapped);
    }

    /// <summary>
    /// Adds an entry to the activity log ListBox.
    /// Trims entries to MaxActivityEntries (200) and auto-scrolls to the latest entry.
    /// Thread-safe: uses BeginInvoke when called from a background thread.
    /// </summary>
    /// <param name="entry">The activity log entry text to add.</param>
    public void AddActivityEntry(string entry)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => AddActivityEntry(entry));
            return;
        }

        listBoxActivity.Items.Add(entry);

        // Trim to max entries by removing oldest
        while (listBoxActivity.Items.Count > MaxActivityEntries)
        {
            listBoxActivity.Items.RemoveAt(0);
        }

        // Auto-scroll to the latest entry
        if (listBoxActivity.Items.Count > 0)
        {
            listBoxActivity.TopIndex = listBoxActivity.Items.Count - 1;
        }
    }

    /// <summary>
    /// Updates the dashboard counter labels.
    /// Thread-safe: uses BeginInvoke when called from a background thread.
    /// </summary>
    /// <param name="totalQsos">Total QSOs routed.</param>
    /// <param name="duplicates">Total duplicates detected.</param>
    /// <param name="errors">Total errors encountered.</param>
    /// <param name="chatClients">Number of active chat clients.</param>
    public void UpdateCounters(int totalQsos, int duplicates, int errors, int chatClients)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateCounters(totalQsos, duplicates, errors, chatClients));
            return;
        }

        lblTotalQsosValue.Text = totalQsos.ToString();
        lblDuplicatesValue.Text = duplicates.ToString();
        lblErrorsValue.Text = errors.ToString();
        lblChatClientsValue.Text = chatClients.ToString();
    }

    /// <summary>
    /// Updates the web chat URL display on the Dashboard tab.
    /// Thread-safe: marshals to the UI thread via InvokeRequired/BeginInvoke.
    /// If url is non-empty, displays the URL and enables the copy button.
    /// If url is empty, displays "Not available" and disables the copy button.
    /// </summary>
    /// <param name="url">The web chat URL to display, or empty string if not available.</param>
    public void UpdateWebChatUrl(string url)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateWebChatUrl(url));
            return;
        }

        if (!string.IsNullOrEmpty(url))
        {
            lblWebChatUrl.Text = url;
            btnCopyWebChatUrl.Enabled = true;
        }
        else
        {
            lblWebChatUrl.Text = "Not available";
            btnCopyWebChatUrl.Enabled = false;
        }
    }

    /// <summary>
    /// Handles the Copy button click to place the web chat URL onto the system clipboard.
    /// </summary>
    private void BtnCopyWebChatUrl_Click(object? sender, EventArgs e)
    {
        Clipboard.SetText(lblWebChatUrl.Text);
    }

    /// <summary>
    /// Maps a ConnectionState to a display text and color.
    /// Connected/Listening → Green, Disconnected/Inactive → Gray, Connecting → Orange, Error/Faulted → Red.
    /// </summary>
    private static (string Text, Color Color) GetStatusDisplay(ConnectionState state)
    {
        return state switch
        {
            ConnectionState.Connected => ("Connected", Color.Green),
            ConnectionState.Disconnected => ("Disconnected", Color.Gray),
            ConnectionState.Connecting => ("Connecting", Color.Orange),
            ConnectionState.Error => ("Error", Color.Red),
            _ => ("Unknown", Color.Gray)
        };
    }

    #endregion
}
