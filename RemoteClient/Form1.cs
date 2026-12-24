using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Windows.Forms;

namespace RemoteClient;

public partial class Form1 : Form
{
    private const byte PacketFrame = 1;

    private const byte CmdMouseMove = 1;
    private const byte CmdMouseDown = 2;
    private const byte CmdMouseUp = 3;
    private const byte CmdMouseWheel = 4;
    private const byte CmdKeyDown = 5;
    private const byte CmdKeyUp = 6;
    private const byte CmdStreamSettings = 7;

    private const int WmSysCommand = 0x0112;
    private const int ScKeyMenu = 0xF100;

    private readonly Panel _topBar;
    private readonly TextBox _txtHost;
    private readonly NumericUpDown _numPort;
    private readonly Button _btnConnect;
    private readonly NumericUpDown _numQuality;
    private readonly NumericUpDown _numFps;
    private readonly Button _btnFullscreen;
    private readonly Label _lblStatus;
    private readonly RemoteScreenView _screenView;
    private readonly System.Windows.Forms.Timer _statsTimer;
    private readonly System.Windows.Forms.Timer _fullscreenBarTimer;

    private readonly object _writeLock = new();
    private readonly HashSet<int> _pressedKeys = new();

    private TcpClient? _client;
    private Stream? _stream;
    private CancellationTokenSource? _sessionCts;
    private CancellationTokenSource? _connectCts;

    internal bool Busy=>_isConnected||_isConnecting;
    internal void LoseFocus()=>ReleaseAllPressedKeys();
    private int _latency;
    private TimeSpan _cpu;
    private long _lastSample;
    private bool _control;
    private bool _isConnected;
    private bool _isConnecting;
    private bool _isFullscreen;

    private FormBorderStyle _savedBorderStyle;
    private FormWindowState _savedWindowState;
    private Rectangle _savedBounds;

    private int _lastMouseX = int.MinValue;
    private int _lastMouseY = int.MinValue;

    private int _framesInSecond;
    private long _bytesInSecond;

    private Bitmap? _pendingFrame;
    private int _uiFrameScheduled;

    public Form1()
    {
        InitializeComponent();

        Text = L("Remote Access — Клиент","Remote Access — Client");
        ClientSize = new Size(1280, 760);
        MinimumSize = new Size(1000, 480);
        KeyPreview = false;

        _topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = Color.FromArgb(30, 32, 38),
            Padding = new Padding(8, 7, 10, 7)
        };

        var controlsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        controlsFlow.Controls.Add(CreateBarLabel("IP:"));
        _txtHost = new TextBox
        {
            Text = "127.0.0.1",
            Width = 125,
            Margin = new Padding(2, 3, 10, 0),
            BackColor = Color.FromArgb(44, 47, 56),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _txtHost.KeyDown += ConnectInput_KeyDown;
        controlsFlow.Controls.Add(_txtHost);

        controlsFlow.Controls.Add(CreateBarLabel(L("Порт:","Port:")));
        _numPort = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 65535,
            Value = 8888,
            Width = 65,
            Margin = new Padding(2, 3, 10, 0),
            BackColor = Color.FromArgb(44, 47, 56),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _numPort.KeyDown += ConnectInput_KeyDown;
        controlsFlow.Controls.Add(_numPort);

        _btnConnect = new Button
        {
            Text = L("Подключиться","Connect"),
            Width = 116,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(46, 125, 210),
            ForeColor = Color.White,
            Margin = new Padding(0, 0, 14, 0),
            Cursor = Cursors.Hand
        };
        _btnConnect.FlatAppearance.BorderSize = 0;
        _btnConnect.Click += BtnConnect_Click;
        controlsFlow.Controls.Add(_btnConnect);

        controlsFlow.Controls.Add(CreateBarLabel(L("Качество:","Quality:")));
        _numQuality = new NumericUpDown
        {
            Minimum = 10,
            Maximum = 100,
            Increment = 5,
            Value = 75,
            Width = 54,
            Margin = new Padding(2, 3, 10, 0),
            BackColor = Color.FromArgb(44, 47, 56),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _numQuality.ValueChanged += StreamSetting_Changed;
        controlsFlow.Controls.Add(_numQuality);

        controlsFlow.Controls.Add(CreateBarLabel("FPS:"));
        _numFps = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 60,
            Increment = 5,
            Value = 20,
            Width = 50,
            Margin = new Padding(2, 3, 10, 0),
            BackColor = Color.FromArgb(44, 47, 56),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _numFps.ValueChanged += StreamSetting_Changed;
        controlsFlow.Controls.Add(_numFps);

        _btnFullscreen = new Button
        {
            Text = "F11",
            Width = 52,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(56, 60, 72),
            ForeColor = Color.White,
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand
        };
        _btnFullscreen.FlatAppearance.BorderSize = 0;
        _btnFullscreen.Click += (_, _) => ToggleFullscreen();
        controlsFlow.Controls.Add(_btnFullscreen);
        ToolsMenu(controlsFlow);

        _lblStatus = new Label
        {
            Dock = DockStyle.Fill,
            Text = L("Отключено","Disconnected"),
            ForeColor = Color.FromArgb(185, 192, 204),
            TextAlign = ContentAlignment.MiddleRight,
            AutoEllipsis = true
        };

        _topBar.Controls.Add(_lblStatus);
        _topBar.Controls.Add(controlsFlow);

        _screenView = new RemoteScreenView
        {
            Dock = DockStyle.Fill
        };
        _screenView.MouseMove += ScreenView_MouseMove;
        _screenView.MouseDown += ScreenView_MouseDown;
        _screenView.MouseUp += ScreenView_MouseUp;
        _screenView.MouseWheel += ScreenView_MouseWheel;
        _screenView.KeyDown += ScreenView_KeyDown;
        _screenView.KeyUp += ScreenView_KeyUp;
        _screenView.FullscreenToggleRequested += ToggleFullscreen;

        if(en)_screenView.ClearFrame("Enter the address and port, then click Connect.");
        Controls.Add(_screenView);
        Controls.Add(_topBar);

        _statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _statsTimer.Tick += StatsTimer_Tick;

        _fullscreenBarTimer = new System.Windows.Forms.Timer { Interval = 120 };
        _fullscreenBarTimer.Tick += FullscreenBarTimer_Tick;

        Deactivate += (_, _) => ReleaseAllPressedKeys();
    }

    private static Label CreateBarLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Color.FromArgb(205, 210, 220),
            Margin = new Padding(0, 6, 2, 0)
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmSysCommand && (m.WParam.ToInt32() & 0xFFF0) == ScKeyMenu && _screenView.Focused)
        {
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _statsTimer.Stop();
        _fullscreenBarTimer.Stop();
        _connectCts?.Cancel();
        DisconnectInternal(L("Отключено","Disconnected"));
        base.OnFormClosing(e);
    }

    private void ConnectInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            BtnConnect_Click(sender, EventArgs.Empty);
        }
    }

    private async void BtnConnect_Click(object? sender, EventArgs e)
    {
        if (_isConnecting)
        {
            _connectCts?.Cancel();
            return;
        }

        if (_isConnected)
        {
            DisconnectInternal(L("Отключено","Disconnected"));
            return;
        }

        string host = _txtHost.Text.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            MessageBox.Show(L("Введите IP-адрес или имя хоста сервера.","Enter an IP address or host name."), L("Подключение","Connection"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtHost.Focus();
            return;
        }

        int port = (int)_numPort.Value;
        await ConnectAsync(host, port);
    }

    private async Task ConnectAsync(string host, int port)
    {
        _isConnecting = true;
        _connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        UpdateConnectionUi(connecting: true, connected: false, statusText: L("Подключение к ","Connecting to ")+host+":"+port);

        TcpClient? newClient = null;
        try
        {
            var code=Microsoft.VisualBasic.Interaction.InputBox(L("Вставьте приглашение от владельца экрана","Paste the invitation from the screen owner"),"Remote Access 2.1");
            if(string.IsNullOrWhiteSpace(code)) throw new OperationCanceledException();
            var invitation=Convert.FromBase64String(code);
            if(invitation.Length!=56) throw new FormatException(L("Неверный формат приглашения","Invalid invitation"));
            newClient = new TcpClient { NoDelay = true };
            await newClient.ConnectAsync(host, port, _connectCts.Token);

            var tls=new System.Net.Security.SslStream(newClient.GetStream(),false,(_,cert,_,_)=>
                cert!=null && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                    cert.GetCertHash(System.Security.Cryptography.HashAlgorithmName.SHA256),invitation.AsSpan(0,32)));
            await tls.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions{TargetHost="RemoteAccess"},_connectCts.Token);
            await tls.WriteAsync(invitation.AsMemory(32),_connectCts.Token);
            var answer=new byte[1];
            await tls.ReadExactlyAsync(answer,_connectCts.Token);
            if(answer[0] is not (1 or 2)) throw new IOException(L("Нет доступа","Access denied"));
            _control=answer[0]==2;
            _client=newClient;
            _stream=tls;
            tls.WriteTimeout=5000;
            _sessionCts = new CancellationTokenSource();
            _isConnected = true;
            _isConnecting = false;
            _lastMouseX = int.MinValue;
            _lastMouseY = int.MinValue;
            Interlocked.Exchange(ref _framesInSecond, 0);
            Interlocked.Exchange(ref _bytesInSecond, 0);

            SendStreamSettings();
            UpdateConnectionUi(connecting: false, connected: true, statusText: L("Подключено к ","Connected to ")+host+":"+port);
            Text=host;
            Journal($"{host}:{port}   TLS   {(_control?"Control":"View")}");
            using(var process=System.Diagnostics.Process.GetCurrentProcess())_cpu=process.TotalProcessorTime;
            _lastSample=Environment.TickCount64;
            _statsTimer.Start();
            _screenView.Focus();

            var token = _sessionCts.Token;
            var stream = _stream;
            var receiveThread = new Thread(() => ReceiveFramesLoop(stream, token))
            {
                IsBackground = true
            };
            receiveThread.Start();
        }
        catch (OperationCanceledException)
        {
            newClient?.Dispose();
            _isConnecting = false;
            UpdateConnectionUi(connecting: false, connected: false, statusText: L("Таймаут или отмена подключения","Timed out or cancelled"));
        }
        catch (Exception ex)
        {
            newClient?.Dispose();
            _isConnecting = false;
            UpdateConnectionUi(connecting: false, connected: false, statusText: L("Ошибка подключения","Connection error"));
            MessageBox.Show(L("Ошибка подключения","Connection failed")+"\n"+ex.Message, L("Ошибка подключения","Connection error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _connectCts?.Dispose();
            _connectCts = null;
        }
    }

    private void DisconnectInternal(string statusText)
    {
        ReleaseAllPressedKeys();
        if(_isConnected)Journal("Closed");
        _statsTimer.Stop();

        _isConnected = false;
        _isConnecting = false;

        try { _sessionCts?.Cancel(); } catch { }
        try { _stream?.Close(); } catch { }
        try { _client?.Close(); } catch { }

        _sessionCts?.Dispose();
        _sessionCts = null;
        _stream = null;
        _client = null;

        var leftover = Interlocked.Exchange(ref _pendingFrame, null);
        leftover?.Dispose();
        Volatile.Write(ref _uiFrameScheduled, 0);

        if (!IsDisposed)
        {
            _screenView.ClearFrame(L("Нет подключения.\nУкажите IP и порт выше и нажмите «Подключиться».","Enter the address and port, then click Connect."));
            UpdateConnectionUi(connecting: false, connected: false, statusText: statusText);
        }
    }

    private void UpdateConnectionUi(bool connecting, bool connected, string statusText)
    {
        _txtHost.Enabled = !connecting && !connected;
        _numPort.Enabled = !connecting && !connected;

        if (connecting)
        {
            _btnConnect.Text = L("Отмена","Cancel");
            _btnConnect.BackColor = Color.FromArgb(180, 120, 40);
            _lblStatus.ForeColor = Color.FromArgb(240, 200, 110);
        }
        else if (connected)
        {
            _btnConnect.Text = L("Отключиться","Disconnect");
            _btnConnect.BackColor = Color.FromArgb(185, 62, 62);
            _lblStatus.ForeColor = Color.FromArgb(120, 220, 145);
        }
        else
        {
            _btnConnect.Text = L("Подключиться","Connect");
            _btnConnect.BackColor = Color.FromArgb(46, 125, 210);
            _lblStatus.ForeColor = Color.FromArgb(185, 192, 204);
        }

        _lblStatus.Text = statusText;
    }

    private void ToggleFullscreen()
    {
        if(TopLevelControl is not Workspace root)return;
        root.ShowTabs(_isFullscreen);
        if (!_isFullscreen)
        {
            _savedBorderStyle = root.FormBorderStyle;
            _savedWindowState = root.WindowState;
            _savedBounds = root.Bounds;

            _isFullscreen = true;
            _btnFullscreen.Text = L("Окно","Window");

            root.FormBorderStyle = FormBorderStyle.None;
            root.WindowState = FormWindowState.Normal;
            root.Bounds = Screen.FromControl(this).Bounds;

            _topBar.Dock = DockStyle.None;
            _topBar.Location = new Point(0, 0);
            _topBar.Width = ClientSize.Width;
            _topBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _topBar.Visible = false;
            _topBar.BringToFront();

            _fullscreenBarTimer.Start();
            _screenView.Focus();
        }
        else
        {
            _isFullscreen = false;
            _fullscreenBarTimer.Stop();
            _btnFullscreen.Text = "F11";

            _topBar.Dock = DockStyle.Top;
            _topBar.Visible = true;
            _screenView.BringToFront();

            root.FormBorderStyle = _savedBorderStyle;
            root.WindowState = _savedWindowState;
            if (_savedWindowState == FormWindowState.Normal)
            {
                root.Bounds = _savedBounds;
            }

            _screenView.Focus();
        }
    }

    private void FullscreenBarTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isFullscreen || IsDisposed) return;

        Point cursorInForm = PointToClient(Cursor.Position);
        bool cursorInsideWindow = ClientRectangle.Contains(cursorInForm);

        if (!_topBar.Visible)
        {
            if (cursorInsideWindow && cursorInForm.Y <= 4)
            {
                _topBar.Width = ClientSize.Width;
                _topBar.Visible = true;
                _topBar.BringToFront();
            }
        }
        else
        {
            bool editingTopBar = _txtHost.Focused || _numPort.Focused || _numQuality.Focused || _numFps.Focused;
            if (!editingTopBar && (!cursorInsideWindow || cursorInForm.Y > _topBar.Height + 14))
            {
                _topBar.Visible = false;
            }
        }
    }

    private void StatsTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isConnected) return;

        var ping = new byte[9];
        ping[0]=8;
        BitConverter.TryWriteBytes(ping.AsSpan(1), Environment.TickCount64);
        SendPacket(ping);
        int fps = Interlocked.Exchange(ref _framesInSecond, 0);
        long bytes = Interlocked.Exchange(ref _bytesInSecond, 0);
        long now=Environment.TickCount64;
        long elapsed=Math.Max(1,now-_lastSample);
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        var current=process.TotalProcessorTime;
        double percent=(current-_cpu).TotalMilliseconds*100/elapsed/Environment.ProcessorCount;
        _cpu=current;
        _lastSample=now;
        double kbps = bytes / 1024.0 * 1000/elapsed;
        fps=(int)Math.Round(fps*1000.0/elapsed);
        if(autoQuality.Checked && fps>0){
            if(fps < (double)_numFps.Value * .7 && _numQuality.Value>30)_numQuality.Value-=5;
            else if(fps >= (double)_numFps.Value * .95 && _numQuality.Value<85)_numQuality.Value+=5;
        }
        Size res = _screenView.RemoteResolution;
        string resText = res.IsEmpty ? "" : $"{res.Width}×{res.Height} • ";

        _lblStatus.Text = $"{(_control?L("Управление","Control"):L("Просмотр","View"))} • {resText}{fps} FPS • {kbps:F0} KiB/s • {_latency} ms • CPU {percent:F1}%";
    }

    private void StreamSetting_Changed(object? sender, EventArgs e)
    {
        SendStreamSettings();
    }

    private void SendStreamSettings()
    {
        if (!_isConnected) return;
        byte[] packet =
        [
            CmdStreamSettings,
            (byte)_numQuality.Value,
            (byte)_numFps.Value
        ];
        SendPacket(packet);
    }

    private void ScreenView_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_isConnected || !_screenView.TryMapToRemote(e.Location, out int remoteX, out int remoteY))
        {
            return;
        }

        if (remoteX == _lastMouseX && remoteY == _lastMouseY)
        {
            return;
        }

        _lastMouseX = remoteX;
        _lastMouseY = remoteY;

        byte[] packet = new byte[9];
        packet[0] = CmdMouseMove;
        BitConverter.TryWriteBytes(packet.AsSpan(1, 4), remoteX);
        BitConverter.TryWriteBytes(packet.AsSpan(5, 4), remoteY);
        SendPacket(packet);
    }

    private void ScreenView_MouseDown(object? sender, MouseEventArgs e)
    {
        _screenView.Focus();
        SendMouseButtonPacket(CmdMouseDown, e);
    }

    private void ScreenView_MouseUp(object? sender, MouseEventArgs e)
    {
        SendMouseButtonPacket(CmdMouseUp, e);
    }

    private void SendMouseButtonPacket(byte command, MouseEventArgs e)
    {
        if (!_isConnected || !_screenView.TryMapToRemote(e.Location, out int remoteX, out int remoteY))
        {
            return;
        }

        byte button = e.Button switch
        {
            MouseButtons.Left => 1,
            MouseButtons.Right => 2,
            MouseButtons.Middle => 3,
            _ => 0
        };
        if (button == 0) return;

        _lastMouseX = remoteX;
        _lastMouseY = remoteY;

        byte[] packet = new byte[10];
        packet[0] = command;
        packet[1] = button;
        BitConverter.TryWriteBytes(packet.AsSpan(2, 4), remoteX);
        BitConverter.TryWriteBytes(packet.AsSpan(6, 4), remoteY);
        SendPacket(packet);
    }

    private void ScreenView_MouseWheel(object? sender, MouseEventArgs e)
    {
        if (!_isConnected || e.Delta == 0 || !_screenView.TryMapToRemote(e.Location, out int remoteX, out int remoteY))
        {
            return;
        }

        byte[] packet = new byte[13];
        packet[0] = CmdMouseWheel;
        BitConverter.TryWriteBytes(packet.AsSpan(1, 4), e.Delta);
        BitConverter.TryWriteBytes(packet.AsSpan(5, 4), remoteX);
        BitConverter.TryWriteBytes(packet.AsSpan(9, 4), remoteY);
        SendPacket(packet);
    }

    private void ScreenView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!_isConnected) return;

        e.Handled = true;
        e.SuppressKeyPress = true;

        int vk = (int)e.KeyCode;
        if (vk == 0) return;

        _pressedKeys.Add(vk);
        SendKeyPacket(CmdKeyDown, vk);
    }

    private void ScreenView_KeyUp(object? sender, KeyEventArgs e)
    {
        if (!_isConnected) return;

        e.Handled = true;
        e.SuppressKeyPress = true;

        int vk = (int)e.KeyCode;
        if (vk == 0) return;

        _pressedKeys.Remove(vk);
        SendKeyPacket(CmdKeyUp, vk);
    }

    private void ReleaseAllPressedKeys()
    {
        if (_pressedKeys.Count == 0) return;

        foreach (int vk in _pressedKeys.ToArray())
        {
            SendKeyPacket(CmdKeyUp, vk);
        }
        _pressedKeys.Clear();
    }

    private void SendKeyPacket(byte command, int vk)
    {
        byte[] packet = new byte[5];
        packet[0] = command;
        BitConverter.TryWriteBytes(packet.AsSpan(1, 4), vk);
        SendPacket(packet);
    }

    private void SendPacket(byte[] packet)
    {
        if(!_control && packet[0] is >= 1 and <= 6)return;
        Stream? stream = _stream;
        if (stream == null || !_isConnected) return;

        lock (_writeLock)
        {
            try
            {
                stream.Write(packet, 0, packet.Length);
            }
            catch
            {
                // Receive thread handles disconnect cleanup
            }
        }
    }

    private void ReceiveFramesLoop(Stream stream, CancellationToken token)
    {
        var header = new byte[5];

        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!ReadExact(stream, header, 5, token)) break;

                byte packetType = header[0];
                int payloadLength = BitConverter.ToInt32(header, 1);

                if(packetType==8 && payloadLength==8){
                    byte[] pong=new byte[8];
                    stream.ReadExactly(pong);
                    _latency=(int)Math.Clamp(Environment.TickCount64-BitConverter.ToInt64(pong),0,60000);
                    continue;
                }
                if (packetType != PacketFrame || payloadLength <= 0 || payloadLength > 50_000_000)
                {
                    break;
                }

                byte[] imageBytes = System.Buffers.ArrayPool<byte>.Shared.Rent(payloadLength);
                Bitmap frameCopy;
                try {
                if (!ReadExact(stream, imageBytes, payloadLength, token)) break;

                using var ms = new MemoryStream(imageBytes,0,payloadLength,false);
                using var decoded = Image.FromStream(ms);
                frameCopy = new Bitmap(decoded);
                } finally { System.Buffers.ArrayPool<byte>.Shared.Return(imageBytes,true); }

                Interlocked.Increment(ref _framesInSecond);
                Interlocked.Add(ref _bytesInSecond, payloadLength + 5);

                if (token.IsCancellationRequested || IsDisposed)
                {
                    frameCopy.Dispose();
                    break;
                }

                var dropped = Interlocked.Exchange(ref _pendingFrame, frameCopy);
                dropped?.Dispose();

                if (Interlocked.CompareExchange(ref _uiFrameScheduled, 1, 0) == 0)
                {
                    try
                    {
                        BeginInvoke(() =>
                        {
                            Volatile.Write(ref _uiFrameScheduled, 0);
                            var nextFrame = Interlocked.Exchange(ref _pendingFrame, null);
                            if (nextFrame == null) return;

                            if (token.IsCancellationRequested || IsDisposed)
                            {
                                nextFrame.Dispose();
                                return;
                            }
                            _screenView.SetFrame(nextFrame);
                        });
                    }
                    catch (ObjectDisposedException)
                    {
                        var stale = Interlocked.Exchange(ref _pendingFrame, null);
                        stale?.Dispose();
                        Volatile.Write(ref _uiFrameScheduled, 0);
                        break;
                    }
                }
            }
        }
        catch
        {
            // Disconnected
        }

        if (!token.IsCancellationRequested && !IsDisposed)
        {
            try
            {
                BeginInvoke(() =>
                {
                    if (!token.IsCancellationRequested && _isConnected && !IsDisposed)
                    {
                        DisconnectInternal(L("Соединение разорвано сервером","The host ended the session"));
                    }
                });
            }
            catch (ObjectDisposedException) { }
        }
    }

    private static bool ReadExact(Stream stream, byte[] buffer, int count, CancellationToken token)
    {
        int offset = 0;
        while (offset < count)
        {
            if (token.IsCancellationRequested) return false;
            int read = stream.Read(buffer, offset, count - offset);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }
}





