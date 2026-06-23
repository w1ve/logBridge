namespace LogBridge.ChatClient;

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

        // Top Panel - Connection settings
        panelTop = new Panel();
        lblCallsign = new Label();
        txtCallsign = new TextBox();
        lblBand = new Label();
        txtBand = new TextBox();
        lblHost = new Label();
        txtHost = new TextBox();
        lblPort = new Label();
        txtPort = new TextBox();
        btnConnect = new Button();
        lblStatus = new Label();

        // Center - Messages
        lstMessages = new ListBox();

        // Bottom Panel - Input
        panelBottom = new Panel();
        txtMessage = new TextBox();
        btnSend = new Button();

        // Reconnect timer
        timerReconnect = new System.Windows.Forms.Timer(components);

        // Band polling timer
        timerBandPoll = new System.Windows.Forms.Timer(components);

        // 
        // panelTop
        // 
        panelTop.Dock = DockStyle.Top;
        panelTop.Height = 50;
        panelTop.Padding = new Padding(5);
        panelTop.Controls.Add(lblCallsign);
        panelTop.Controls.Add(txtCallsign);
        panelTop.Controls.Add(lblBand);
        panelTop.Controls.Add(txtBand);
        panelTop.Controls.Add(lblHost);
        panelTop.Controls.Add(txtHost);
        panelTop.Controls.Add(lblPort);
        panelTop.Controls.Add(txtPort);
        panelTop.Controls.Add(btnConnect);
        panelTop.Controls.Add(lblStatus);

        // 
        // lblCallsign
        // 
        lblCallsign.Text = "Callsign:";
        lblCallsign.AutoSize = true;
        lblCallsign.Location = new Point(8, 16);

        // 
        // txtCallsign
        // 
        txtCallsign.Location = new Point(68, 13);
        txtCallsign.Size = new Size(80, 23);
        txtCallsign.MaxLength = 12;

        // 
        // lblBand
        // 
        lblBand.Text = "Band:";
        lblBand.AutoSize = true;
        lblBand.Location = new Point(155, 16);

        // 
        // txtBand
        // 
        txtBand.Location = new Point(195, 13);
        txtBand.Size = new Size(60, 23);
        txtBand.MaxLength = 10;

        // 
        // lblHost
        // 
        lblHost.Text = "Host:";
        lblHost.AutoSize = true;
        lblHost.Location = new Point(265, 16);

        // 
        // txtHost
        // 
        txtHost.Location = new Point(300, 13);
        txtHost.Size = new Size(100, 23);
        txtHost.Text = "localhost";

        // 
        // lblPort
        // 
        lblPort.Text = "Port:";
        lblPort.AutoSize = true;
        lblPort.Location = new Point(408, 16);

        // 
        // txtPort
        // 
        txtPort.Location = new Point(442, 13);
        txtPort.Size = new Size(55, 23);
        txtPort.Text = "7300";

        // 
        // btnConnect
        // 
        btnConnect.Text = "Connect";
        btnConnect.Location = new Point(508, 11);
        btnConnect.Size = new Size(90, 27);
        btnConnect.Click += BtnConnect_Click;

        // 
        // lblStatus
        // 
        lblStatus.Text = "Disconnected";
        lblStatus.AutoSize = true;
        lblStatus.Location = new Point(608, 16);
        lblStatus.ForeColor = Color.Red;

        // 
        // lstMessages
        // 
        lstMessages.Dock = DockStyle.Fill;
        lstMessages.IntegralHeight = false;
        lstMessages.HorizontalScrollbar = true;
        lstMessages.SelectionMode = SelectionMode.None;
        lstMessages.Font = new Font("Consolas", 9F);

        // 
        // panelBottom
        // 
        panelBottom.Dock = DockStyle.Bottom;
        panelBottom.Height = 40;
        panelBottom.Padding = new Padding(5);
        panelBottom.Controls.Add(btnSend);
        panelBottom.Controls.Add(txtMessage);

        // 
        // txtMessage
        // 
        txtMessage.Dock = DockStyle.Fill;
        txtMessage.MaxLength = 500;
        txtMessage.Enabled = false;
        txtMessage.KeyDown += TxtMessage_KeyDown;

        // 
        // btnSend
        // 
        btnSend.Dock = DockStyle.Right;
        btnSend.Text = "Send";
        btnSend.Size = new Size(75, 30);
        btnSend.Enabled = false;
        btnSend.Click += BtnSend_Click;

        // 
        // timerReconnect
        // 
        timerReconnect.Interval = 5000;
        timerReconnect.Tick += TimerReconnect_Tick;

        // 
        // timerBandPoll
        // 
        timerBandPoll.Interval = 10000;
        timerBandPoll.Tick += TimerBandPoll_Tick;

        // 
        // Form1
        // 
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(800, 500);
        Text = "LogBridge Chat";
        Controls.Add(lstMessages);
        Controls.Add(panelTop);
        Controls.Add(panelBottom);
        StartPosition = FormStartPosition.CenterScreen;
        FormClosing += Form1_FormClosing;
        Load += Form1_Load;
    }

    #endregion

    private Panel panelTop;
    private Label lblCallsign;
    private TextBox txtCallsign;
    private Label lblBand;
    private TextBox txtBand;
    private Label lblHost;
    private TextBox txtHost;
    private Label lblPort;
    private TextBox txtPort;
    private Button btnConnect;
    private Label lblStatus;
    private ListBox lstMessages;
    private Panel panelBottom;
    private TextBox txtMessage;
    private Button btnSend;
    private System.Windows.Forms.Timer timerReconnect;
    private System.Windows.Forms.Timer timerBandPoll;
}
