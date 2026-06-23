namespace LogBridge.Bridge;

partial class Form1
{
    /// <summary>
    ///  Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    ///  Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    ///  Required method for Designer support - do not modify
    ///  the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(Form1));

        // Main TabControl
        tabControlMain = new TabControl();
        tabPageDashboard = new TabPage();
        tabPageLogViewer = new TabPage();
        tabPageSettings = new TabPage();
        tabPageChat = new TabPage();

        // Dashboard tab controls
        panelDashboardStatus = new Panel();
        lblN3FjpStatus = new Label();
        lblN3FjpStatusValue = new Label();
        lblN1MmStatus = new Label();
        lblN1MmStatusValue = new Label();
        lblChatServerStatus = new Label();
        lblChatServerStatusValue = new Label();
        lblWebServerStatus = new Label();
        lblWebServerStatusValue = new Label();
        lblWebChatUrlHeader = new Label();
        lblWebChatUrl = new Label();
        btnCopyWebChatUrl = new Button();
        panelDashboardCounters = new Panel();
        lblTotalQsos = new Label();
        lblTotalQsosValue = new Label();
        lblDuplicates = new Label();
        lblDuplicatesValue = new Label();
        lblErrors = new Label();
        lblErrorsValue = new Label();
        lblChatClients = new Label();
        lblChatClientsValue = new Label();
        listBoxActivity = new ListBox();
        lblActivityHeader = new Label();

        // Log Viewer tab controls
        panelLogFilter = new Panel();
        lblLogLevel = new Label();
        comboBoxLogLevel = new ComboBox();
        btnClearLog = new Button();
        richTextBoxLog = new RichTextBox();

        // Settings tab controls
        panelSettings = new Panel();
        lblN3FjpHost = new Label();
        txtN3FjpHost = new TextBox();
        lblN3FjpPort = new Label();
        txtN3FjpPort = new TextBox();
        lblN1MmPort = new Label();
        txtN1MmPort = new TextBox();
        lblChatPort = new Label();
        txtChatPort = new TextBox();
        lblWebPort = new Label();
        txtWebPort = new TextBox();
        lblDiscoveryPort = new Label();
        txtDiscoveryPort = new TextBox();
        btnSaveSettings = new Button();
        lblSettingsStatus = new Label();

        // Chat tab controls
        lblChatPlaceholder = new Label();

        // NotifyIcon for system tray
        notifyIconTray = new NotifyIcon(components);
        contextMenuTray = new ContextMenuStrip(components);
        toolStripMenuItemRestore = new ToolStripMenuItem();
        toolStripMenuItemExit = new ToolStripMenuItem();

        // Suspend layout
        tabControlMain.SuspendLayout();
        tabPageDashboard.SuspendLayout();
        tabPageLogViewer.SuspendLayout();
        tabPageSettings.SuspendLayout();
        tabPageChat.SuspendLayout();
        panelDashboardStatus.SuspendLayout();
        panelDashboardCounters.SuspendLayout();
        panelLogFilter.SuspendLayout();
        panelSettings.SuspendLayout();
        contextMenuTray.SuspendLayout();
        SuspendLayout();

        //
        // tabControlMain
        //
        tabControlMain.Controls.Add(tabPageDashboard);
        tabControlMain.Controls.Add(tabPageLogViewer);
        tabControlMain.Controls.Add(tabPageSettings);
        tabControlMain.Controls.Add(tabPageChat);
        tabControlMain.Dock = DockStyle.Fill;
        tabControlMain.Location = new Point(0, 0);
        tabControlMain.Name = "tabControlMain";
        tabControlMain.SelectedIndex = 0;
        tabControlMain.Size = new Size(900, 550);
        tabControlMain.TabIndex = 0;

        // =====================
        // Dashboard Tab
        // =====================
        tabPageDashboard.Controls.Add(listBoxActivity);
        tabPageDashboard.Controls.Add(lblActivityHeader);
        tabPageDashboard.Controls.Add(panelDashboardCounters);
        tabPageDashboard.Controls.Add(panelDashboardStatus);
        tabPageDashboard.Location = new Point(4, 29);
        tabPageDashboard.Name = "tabPageDashboard";
        tabPageDashboard.Padding = new Padding(8);
        tabPageDashboard.Size = new Size(892, 517);
        tabPageDashboard.TabIndex = 0;
        tabPageDashboard.Text = "Dashboard";
        tabPageDashboard.UseVisualStyleBackColor = true;

        //
        // panelDashboardStatus - Connection status indicators
        //
        panelDashboardStatus.Controls.Add(btnCopyWebChatUrl);
        panelDashboardStatus.Controls.Add(lblWebChatUrl);
        panelDashboardStatus.Controls.Add(lblWebChatUrlHeader);
        panelDashboardStatus.Controls.Add(lblWebServerStatusValue);
        panelDashboardStatus.Controls.Add(lblWebServerStatus);
        panelDashboardStatus.Controls.Add(lblChatServerStatusValue);
        panelDashboardStatus.Controls.Add(lblChatServerStatus);
        panelDashboardStatus.Controls.Add(lblN1MmStatusValue);
        panelDashboardStatus.Controls.Add(lblN1MmStatus);
        panelDashboardStatus.Controls.Add(lblN3FjpStatusValue);
        panelDashboardStatus.Controls.Add(lblN3FjpStatus);
        panelDashboardStatus.Dock = DockStyle.Top;
        panelDashboardStatus.Location = new Point(8, 8);
        panelDashboardStatus.Name = "panelDashboardStatus";
        panelDashboardStatus.Size = new Size(876, 100);
        panelDashboardStatus.TabIndex = 0;

        //
        // lblN3FjpStatus
        //
        lblN3FjpStatus.AutoSize = true;
        lblN3FjpStatus.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblN3FjpStatus.Location = new Point(8, 8);
        lblN3FjpStatus.Name = "lblN3FjpStatus";
        lblN3FjpStatus.Size = new Size(70, 20);
        lblN3FjpStatus.TabIndex = 0;
        lblN3FjpStatus.Text = "N3FJP:";

        //
        // lblN3FjpStatusValue
        //
        lblN3FjpStatusValue.AutoSize = true;
        lblN3FjpStatusValue.ForeColor = Color.Gray;
        lblN3FjpStatusValue.Location = new Point(80, 8);
        lblN3FjpStatusValue.Name = "lblN3FjpStatusValue";
        lblN3FjpStatusValue.Size = new Size(90, 20);
        lblN3FjpStatusValue.TabIndex = 1;
        lblN3FjpStatusValue.Text = "Disconnected";

        //
        // lblN1MmStatus
        //
        lblN1MmStatus.AutoSize = true;
        lblN1MmStatus.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblN1MmStatus.Location = new Point(220, 8);
        lblN1MmStatus.Name = "lblN1MmStatus";
        lblN1MmStatus.Size = new Size(70, 20);
        lblN1MmStatus.TabIndex = 2;
        lblN1MmStatus.Text = "N1MM+:";

        //
        // lblN1MmStatusValue
        //
        lblN1MmStatusValue.AutoSize = true;
        lblN1MmStatusValue.ForeColor = Color.Gray;
        lblN1MmStatusValue.Location = new Point(300, 8);
        lblN1MmStatusValue.Name = "lblN1MmStatusValue";
        lblN1MmStatusValue.Size = new Size(60, 20);
        lblN1MmStatusValue.TabIndex = 3;
        lblN1MmStatusValue.Text = "Inactive";

        //
        // lblChatServerStatus
        //
        lblChatServerStatus.AutoSize = true;
        lblChatServerStatus.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblChatServerStatus.Location = new Point(8, 38);
        lblChatServerStatus.Name = "lblChatServerStatus";
        lblChatServerStatus.Size = new Size(50, 20);
        lblChatServerStatus.TabIndex = 4;
        lblChatServerStatus.Text = "Chat:";

        //
        // lblChatServerStatusValue
        //
        lblChatServerStatusValue.AutoSize = true;
        lblChatServerStatusValue.ForeColor = Color.Gray;
        lblChatServerStatusValue.Location = new Point(80, 38);
        lblChatServerStatusValue.Name = "lblChatServerStatusValue";
        lblChatServerStatusValue.Size = new Size(60, 20);
        lblChatServerStatusValue.TabIndex = 5;
        lblChatServerStatusValue.Text = "Inactive";

        //
        // lblWebServerStatus
        //
        lblWebServerStatus.AutoSize = true;
        lblWebServerStatus.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblWebServerStatus.Location = new Point(220, 38);
        lblWebServerStatus.Name = "lblWebServerStatus";
        lblWebServerStatus.Size = new Size(50, 20);
        lblWebServerStatus.TabIndex = 6;
        lblWebServerStatus.Text = "Web:";

        //
        // lblWebServerStatusValue
        //
        lblWebServerStatusValue.AutoSize = true;
        lblWebServerStatusValue.ForeColor = Color.Gray;
        lblWebServerStatusValue.Location = new Point(300, 38);
        lblWebServerStatusValue.Name = "lblWebServerStatusValue";
        lblWebServerStatusValue.Size = new Size(60, 20);
        lblWebServerStatusValue.TabIndex = 7;
        lblWebServerStatusValue.Text = "Inactive";

        //
        // lblWebChatUrlHeader
        //
        lblWebChatUrlHeader.AutoSize = true;
        lblWebChatUrlHeader.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblWebChatUrlHeader.Location = new Point(8, 68);
        lblWebChatUrlHeader.Name = "lblWebChatUrlHeader";
        lblWebChatUrlHeader.Size = new Size(110, 20);
        lblWebChatUrlHeader.TabIndex = 8;
        lblWebChatUrlHeader.Text = "Web Chat URL:";

        //
        // lblWebChatUrl
        //
        lblWebChatUrl.AutoSize = true;
        lblWebChatUrl.Location = new Point(130, 68);
        lblWebChatUrl.Name = "lblWebChatUrl";
        lblWebChatUrl.Size = new Size(0, 20);
        lblWebChatUrl.TabIndex = 9;
        lblWebChatUrl.Text = "";

        //
        // btnCopyWebChatUrl
        //
        btnCopyWebChatUrl.Enabled = false;
        btnCopyWebChatUrl.Location = new Point(420, 64);
        btnCopyWebChatUrl.Name = "btnCopyWebChatUrl";
        btnCopyWebChatUrl.Size = new Size(60, 28);
        btnCopyWebChatUrl.TabIndex = 10;
        btnCopyWebChatUrl.Text = "Copy";
        btnCopyWebChatUrl.UseVisualStyleBackColor = true;

        //
        // panelDashboardCounters - QSO counters
        //
        panelDashboardCounters.Controls.Add(lblChatClientsValue);
        panelDashboardCounters.Controls.Add(lblChatClients);
        panelDashboardCounters.Controls.Add(lblErrorsValue);
        panelDashboardCounters.Controls.Add(lblErrors);
        panelDashboardCounters.Controls.Add(lblDuplicatesValue);
        panelDashboardCounters.Controls.Add(lblDuplicates);
        panelDashboardCounters.Controls.Add(lblTotalQsosValue);
        panelDashboardCounters.Controls.Add(lblTotalQsos);
        panelDashboardCounters.Dock = DockStyle.Top;
        panelDashboardCounters.Location = new Point(8, 108);
        panelDashboardCounters.Name = "panelDashboardCounters";
        panelDashboardCounters.Size = new Size(876, 40);
        panelDashboardCounters.TabIndex = 1;

        //
        // lblTotalQsos
        //
        lblTotalQsos.AutoSize = true;
        lblTotalQsos.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblTotalQsos.Location = new Point(8, 10);
        lblTotalQsos.Name = "lblTotalQsos";
        lblTotalQsos.Size = new Size(80, 20);
        lblTotalQsos.TabIndex = 0;
        lblTotalQsos.Text = "QSOs:";

        //
        // lblTotalQsosValue
        //
        lblTotalQsosValue.AutoSize = true;
        lblTotalQsosValue.Location = new Point(80, 10);
        lblTotalQsosValue.Name = "lblTotalQsosValue";
        lblTotalQsosValue.Size = new Size(20, 20);
        lblTotalQsosValue.TabIndex = 1;
        lblTotalQsosValue.Text = "0";

        //
        // lblDuplicates
        //
        lblDuplicates.AutoSize = true;
        lblDuplicates.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblDuplicates.Location = new Point(150, 10);
        lblDuplicates.Name = "lblDuplicates";
        lblDuplicates.Size = new Size(80, 20);
        lblDuplicates.TabIndex = 2;
        lblDuplicates.Text = "Dupes:";

        //
        // lblDuplicatesValue
        //
        lblDuplicatesValue.AutoSize = true;
        lblDuplicatesValue.Location = new Point(220, 10);
        lblDuplicatesValue.Name = "lblDuplicatesValue";
        lblDuplicatesValue.Size = new Size(20, 20);
        lblDuplicatesValue.TabIndex = 3;
        lblDuplicatesValue.Text = "0";

        //
        // lblErrors
        //
        lblErrors.AutoSize = true;
        lblErrors.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblErrors.Location = new Point(300, 10);
        lblErrors.Name = "lblErrors";
        lblErrors.Size = new Size(60, 20);
        lblErrors.TabIndex = 4;
        lblErrors.Text = "Errors:";

        //
        // lblErrorsValue
        //
        lblErrorsValue.AutoSize = true;
        lblErrorsValue.ForeColor = Color.Red;
        lblErrorsValue.Location = new Point(370, 10);
        lblErrorsValue.Name = "lblErrorsValue";
        lblErrorsValue.Size = new Size(20, 20);
        lblErrorsValue.TabIndex = 5;
        lblErrorsValue.Text = "0";

        //
        // lblChatClients
        //
        lblChatClients.AutoSize = true;
        lblChatClients.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblChatClients.Location = new Point(440, 10);
        lblChatClients.Name = "lblChatClients";
        lblChatClients.Size = new Size(100, 20);
        lblChatClients.TabIndex = 6;
        lblChatClients.Text = "Chat Clients:";

        //
        // lblChatClientsValue
        //
        lblChatClientsValue.AutoSize = true;
        lblChatClientsValue.Location = new Point(550, 10);
        lblChatClientsValue.Name = "lblChatClientsValue";
        lblChatClientsValue.Size = new Size(20, 20);
        lblChatClientsValue.TabIndex = 7;
        lblChatClientsValue.Text = "0";

        //
        // lblActivityHeader
        //
        lblActivityHeader.AutoSize = true;
        lblActivityHeader.Dock = DockStyle.Top;
        lblActivityHeader.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        lblActivityHeader.Location = new Point(8, 148);
        lblActivityHeader.Name = "lblActivityHeader";
        lblActivityHeader.Padding = new Padding(0, 6, 0, 4);
        lblActivityHeader.Size = new Size(120, 30);
        lblActivityHeader.TabIndex = 2;
        lblActivityHeader.Text = "Recent Activity";

        //
        // listBoxActivity - Activity log
        //
        listBoxActivity.Dock = DockStyle.Fill;
        listBoxActivity.FormattingEnabled = true;
        listBoxActivity.ItemHeight = 20;
        listBoxActivity.Location = new Point(8, 178);
        listBoxActivity.Name = "listBoxActivity";
        listBoxActivity.Size = new Size(876, 331);
        listBoxActivity.TabIndex = 3;

        // =====================
        // Log Viewer Tab
        // =====================
        tabPageLogViewer.Controls.Add(richTextBoxLog);
        tabPageLogViewer.Controls.Add(panelLogFilter);
        tabPageLogViewer.Location = new Point(4, 29);
        tabPageLogViewer.Name = "tabPageLogViewer";
        tabPageLogViewer.Padding = new Padding(8);
        tabPageLogViewer.Size = new Size(892, 517);
        tabPageLogViewer.TabIndex = 1;
        tabPageLogViewer.Text = "Log Viewer";
        tabPageLogViewer.UseVisualStyleBackColor = true;

        //
        // panelLogFilter
        //
        panelLogFilter.Controls.Add(btnClearLog);
        panelLogFilter.Controls.Add(comboBoxLogLevel);
        panelLogFilter.Controls.Add(lblLogLevel);
        panelLogFilter.Dock = DockStyle.Top;
        panelLogFilter.Location = new Point(8, 8);
        panelLogFilter.Name = "panelLogFilter";
        panelLogFilter.Size = new Size(876, 40);
        panelLogFilter.TabIndex = 0;

        //
        // lblLogLevel
        //
        lblLogLevel.AutoSize = true;
        lblLogLevel.Location = new Point(8, 10);
        lblLogLevel.Name = "lblLogLevel";
        lblLogLevel.Size = new Size(70, 20);
        lblLogLevel.TabIndex = 0;
        lblLogLevel.Text = "Log Level:";

        //
        // comboBoxLogLevel
        //
        comboBoxLogLevel.DropDownStyle = ComboBoxStyle.DropDownList;
        comboBoxLogLevel.FormattingEnabled = true;
        comboBoxLogLevel.Items.AddRange(new object[] { "Informational", "Debug" });
        comboBoxLogLevel.Location = new Point(90, 6);
        comboBoxLogLevel.Name = "comboBoxLogLevel";
        comboBoxLogLevel.Size = new Size(150, 28);
        comboBoxLogLevel.TabIndex = 1;

        //
        // btnClearLog
        //
        btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnClearLog.Location = new Point(780, 5);
        btnClearLog.Name = "btnClearLog";
        btnClearLog.Size = new Size(88, 30);
        btnClearLog.TabIndex = 2;
        btnClearLog.Text = "Clear";
        btnClearLog.UseVisualStyleBackColor = true;
        btnClearLog.Click += BtnClearLog_Click;

        //
        // richTextBoxLog
        //
        richTextBoxLog.Dock = DockStyle.Fill;
        richTextBoxLog.Font = new Font("Consolas", 9F);
        richTextBoxLog.Location = new Point(8, 48);
        richTextBoxLog.Name = "richTextBoxLog";
        richTextBoxLog.ReadOnly = true;
        richTextBoxLog.Size = new Size(876, 461);
        richTextBoxLog.TabIndex = 1;
        richTextBoxLog.Text = "";
        richTextBoxLog.WordWrap = false;

        // =====================
        // Settings Tab
        // =====================
        tabPageSettings.Controls.Add(panelSettings);
        tabPageSettings.Location = new Point(4, 29);
        tabPageSettings.Name = "tabPageSettings";
        tabPageSettings.Padding = new Padding(8);
        tabPageSettings.Size = new Size(892, 517);
        tabPageSettings.TabIndex = 2;
        tabPageSettings.Text = "Settings";
        tabPageSettings.UseVisualStyleBackColor = true;

        //
        // panelSettings
        //
        panelSettings.Controls.Add(lblSettingsStatus);
        panelSettings.Controls.Add(btnSaveSettings);
        panelSettings.Controls.Add(txtDiscoveryPort);
        panelSettings.Controls.Add(lblDiscoveryPort);
        panelSettings.Controls.Add(txtWebPort);
        panelSettings.Controls.Add(lblWebPort);
        panelSettings.Controls.Add(txtChatPort);
        panelSettings.Controls.Add(lblChatPort);
        panelSettings.Controls.Add(txtN1MmPort);
        panelSettings.Controls.Add(lblN1MmPort);
        panelSettings.Controls.Add(txtN3FjpPort);
        panelSettings.Controls.Add(lblN3FjpPort);
        panelSettings.Controls.Add(txtN3FjpHost);
        panelSettings.Controls.Add(lblN3FjpHost);
        panelSettings.Dock = DockStyle.Fill;
        panelSettings.Location = new Point(8, 8);
        panelSettings.Name = "panelSettings";
        panelSettings.Size = new Size(876, 501);
        panelSettings.TabIndex = 0;

        //
        // lblN3FjpHost
        //
        lblN3FjpHost.AutoSize = true;
        lblN3FjpHost.Location = new Point(20, 20);
        lblN3FjpHost.Name = "lblN3FjpHost";
        lblN3FjpHost.Size = new Size(100, 20);
        lblN3FjpHost.TabIndex = 0;
        lblN3FjpHost.Text = "N3FJP Host:";

        //
        // txtN3FjpHost
        //
        txtN3FjpHost.Location = new Point(180, 17);
        txtN3FjpHost.Name = "txtN3FjpHost";
        txtN3FjpHost.Size = new Size(200, 27);
        txtN3FjpHost.TabIndex = 1;
        txtN3FjpHost.Text = "localhost";

        //
        // lblN3FjpPort
        //
        lblN3FjpPort.AutoSize = true;
        lblN3FjpPort.Location = new Point(20, 60);
        lblN3FjpPort.Name = "lblN3FjpPort";
        lblN3FjpPort.Size = new Size(100, 20);
        lblN3FjpPort.TabIndex = 2;
        lblN3FjpPort.Text = "N3FJP Port:";

        //
        // txtN3FjpPort
        //
        txtN3FjpPort.Location = new Point(180, 57);
        txtN3FjpPort.Name = "txtN3FjpPort";
        txtN3FjpPort.Size = new Size(100, 27);
        txtN3FjpPort.TabIndex = 3;
        txtN3FjpPort.Text = "1100";

        //
        // lblN1MmPort
        //
        lblN1MmPort.AutoSize = true;
        lblN1MmPort.Location = new Point(20, 100);
        lblN1MmPort.Name = "lblN1MmPort";
        lblN1MmPort.Size = new Size(140, 20);
        lblN1MmPort.TabIndex = 4;
        lblN1MmPort.Text = "N1MM+ UDP Port:";

        //
        // txtN1MmPort
        //
        txtN1MmPort.Location = new Point(180, 97);
        txtN1MmPort.Name = "txtN1MmPort";
        txtN1MmPort.Size = new Size(100, 27);
        txtN1MmPort.TabIndex = 5;
        txtN1MmPort.Text = "12060";

        //
        // lblChatPort
        //
        lblChatPort.AutoSize = true;
        lblChatPort.Location = new Point(20, 140);
        lblChatPort.Name = "lblChatPort";
        lblChatPort.Size = new Size(140, 20);
        lblChatPort.TabIndex = 6;
        lblChatPort.Text = "Chat Server Port:";

        //
        // txtChatPort
        //
        txtChatPort.Location = new Point(180, 137);
        txtChatPort.Name = "txtChatPort";
        txtChatPort.Size = new Size(100, 27);
        txtChatPort.TabIndex = 7;
        txtChatPort.Text = "7300";

        //
        // lblWebPort
        //
        lblWebPort.AutoSize = true;
        lblWebPort.Location = new Point(20, 180);
        lblWebPort.Name = "lblWebPort";
        lblWebPort.Size = new Size(130, 20);
        lblWebPort.TabIndex = 8;
        lblWebPort.Text = "Web Server Port:";

        //
        // txtWebPort
        //
        txtWebPort.Location = new Point(180, 177);
        txtWebPort.Name = "txtWebPort";
        txtWebPort.Size = new Size(100, 27);
        txtWebPort.TabIndex = 9;
        txtWebPort.Text = "8080";

        //
        // lblDiscoveryPort
        //
        lblDiscoveryPort.AutoSize = true;
        lblDiscoveryPort.Location = new Point(20, 220);
        lblDiscoveryPort.Name = "lblDiscoveryPort";
        lblDiscoveryPort.Size = new Size(140, 20);
        lblDiscoveryPort.TabIndex = 10;
        lblDiscoveryPort.Text = "Discovery Port:";

        //
        // txtDiscoveryPort
        //
        txtDiscoveryPort.Location = new Point(180, 217);
        txtDiscoveryPort.Name = "txtDiscoveryPort";
        txtDiscoveryPort.Size = new Size(100, 27);
        txtDiscoveryPort.TabIndex = 11;
        txtDiscoveryPort.Text = "7310";

        //
        // btnSaveSettings
        //
        btnSaveSettings.Location = new Point(180, 270);
        btnSaveSettings.Name = "btnSaveSettings";
        btnSaveSettings.Size = new Size(100, 35);
        btnSaveSettings.TabIndex = 12;
        btnSaveSettings.Text = "Save";
        btnSaveSettings.UseVisualStyleBackColor = true;
        btnSaveSettings.Click += BtnSaveSettings_Click;

        //
        // lblSettingsStatus
        //
        lblSettingsStatus.AutoSize = true;
        lblSettingsStatus.ForeColor = Color.Green;
        lblSettingsStatus.Location = new Point(290, 278);
        lblSettingsStatus.Name = "lblSettingsStatus";
        lblSettingsStatus.Size = new Size(0, 20);
        lblSettingsStatus.TabIndex = 13;

        // =====================
        // Chat Tab
        // =====================
        tabPageChat.Controls.Add(lblChatPlaceholder);
        tabPageChat.Location = new Point(4, 29);
        tabPageChat.Name = "tabPageChat";
        tabPageChat.Padding = new Padding(8);
        tabPageChat.Size = new Size(892, 517);
        tabPageChat.TabIndex = 3;
        tabPageChat.Text = "Chat";
        tabPageChat.UseVisualStyleBackColor = true;

        //
        // lblChatPlaceholder
        //
        lblChatPlaceholder.Dock = DockStyle.Fill;
        lblChatPlaceholder.Font = new Font("Segoe UI", 12F);
        lblChatPlaceholder.ForeColor = Color.Gray;
        lblChatPlaceholder.Location = new Point(8, 8);
        lblChatPlaceholder.Name = "lblChatPlaceholder";
        lblChatPlaceholder.Size = new Size(876, 501);
        lblChatPlaceholder.TabIndex = 0;
        lblChatPlaceholder.Text = "Embedded chat view (optional)\r\nUse the standalone Chat Client for full functionality.";
        lblChatPlaceholder.TextAlign = ContentAlignment.MiddleCenter;

        // =====================
        // NotifyIcon (System Tray)
        // =====================
        //
        // contextMenuTray
        //
        contextMenuTray.Items.AddRange(new ToolStripItem[]
        {
            toolStripMenuItemRestore,
            toolStripMenuItemExit
        });
        contextMenuTray.Name = "contextMenuTray";
        contextMenuTray.Size = new Size(120, 52);

        //
        // toolStripMenuItemRestore
        //
        toolStripMenuItemRestore.Name = "toolStripMenuItemRestore";
        toolStripMenuItemRestore.Size = new Size(119, 24);
        toolStripMenuItemRestore.Text = "Restore";
        toolStripMenuItemRestore.Click += ToolStripMenuItemRestore_Click;

        //
        // toolStripMenuItemExit
        //
        toolStripMenuItemExit.Name = "toolStripMenuItemExit";
        toolStripMenuItemExit.Size = new Size(119, 24);
        toolStripMenuItemExit.Text = "Exit";
        toolStripMenuItemExit.Click += ToolStripMenuItemExit_Click;

        //
        // notifyIconTray
        //
        notifyIconTray.ContextMenuStrip = contextMenuTray;
        notifyIconTray.Icon = Icon;
        notifyIconTray.Text = "LogBridge - N3FJP/N1MM+ Bridge";
        notifyIconTray.Visible = false;
        notifyIconTray.DoubleClick += NotifyIconTray_DoubleClick;

        // =====================
        // Form1
        // =====================
        AutoScaleDimensions = new SizeF(8F, 20F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(900, 550);
        Controls.Add(tabControlMain);
        MinimumSize = new Size(700, 450);
        Name = "Form1";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "LogBridge - N3FJP ↔ N1MM+ Bridge";
        Icon = new Icon(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LogBridge.ico"));
        FormClosing += Form1_FormClosing;
        Load += Form1_Load;
        Resize += Form1_Resize;

        tabControlMain.ResumeLayout(false);
        tabPageDashboard.ResumeLayout(false);
        tabPageDashboard.PerformLayout();
        tabPageLogViewer.ResumeLayout(false);
        tabPageSettings.ResumeLayout(false);
        tabPageChat.ResumeLayout(false);
        panelDashboardStatus.ResumeLayout(false);
        panelDashboardStatus.PerformLayout();
        panelDashboardCounters.ResumeLayout(false);
        panelDashboardCounters.PerformLayout();
        panelLogFilter.ResumeLayout(false);
        panelLogFilter.PerformLayout();
        panelSettings.ResumeLayout(false);
        panelSettings.PerformLayout();
        contextMenuTray.ResumeLayout(false);
        ResumeLayout(false);
    }

    #endregion

    // Main TabControl
    private TabControl tabControlMain;
    private TabPage tabPageDashboard;
    private TabPage tabPageLogViewer;
    private TabPage tabPageSettings;
    private TabPage tabPageChat;

    // Dashboard tab controls
    private Panel panelDashboardStatus;
    private Label lblN3FjpStatus;
    private Label lblN3FjpStatusValue;
    private Label lblN1MmStatus;
    private Label lblN1MmStatusValue;
    private Label lblChatServerStatus;
    private Label lblChatServerStatusValue;
    private Label lblWebServerStatus;
    private Label lblWebServerStatusValue;
    private Label lblWebChatUrlHeader;
    private Label lblWebChatUrl;
    private Button btnCopyWebChatUrl;
    private Panel panelDashboardCounters;
    private Label lblTotalQsos;
    private Label lblTotalQsosValue;
    private Label lblDuplicates;
    private Label lblDuplicatesValue;
    private Label lblErrors;
    private Label lblErrorsValue;
    private Label lblChatClients;
    private Label lblChatClientsValue;
    private ListBox listBoxActivity;
    private Label lblActivityHeader;

    // Log Viewer tab controls
    private Panel panelLogFilter;
    private Label lblLogLevel;
    private ComboBox comboBoxLogLevel;
    private Button btnClearLog;
    private RichTextBox richTextBoxLog;

    // Settings tab controls
    private Panel panelSettings;
    private Label lblN3FjpHost;
    private TextBox txtN3FjpHost;
    private Label lblN3FjpPort;
    private TextBox txtN3FjpPort;
    private Label lblN1MmPort;
    private TextBox txtN1MmPort;
    private Label lblChatPort;
    private TextBox txtChatPort;
    private Label lblWebPort;
    private TextBox txtWebPort;
    private Label lblDiscoveryPort;
    private TextBox txtDiscoveryPort;
    private Button btnSaveSettings;
    private Label lblSettingsStatus;

    // Chat tab controls
    private Label lblChatPlaceholder;

    // System tray
    private NotifyIcon notifyIconTray;
    private ContextMenuStrip contextMenuTray;
    private ToolStripMenuItem toolStripMenuItemRestore;
    private ToolStripMenuItem toolStripMenuItemExit;
}
