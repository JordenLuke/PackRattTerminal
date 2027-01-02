using System;
using System.IO.Ports;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;

namespace PakRattTerminal;

public partial class MainWindow : Window
{
    private static readonly string[] Modes = { "PACKET", "ASCII", "MORSE", "BAUDOT", "AMTOR", "NAVTEX" };

    private readonly PakRattLink _link = new();

    public MainWindow()
    {
        InitializeComponent();
        RestoreWindowBounds();

        BaudBox.ItemsSource = new[] { 300, 1200, 2400, 4800, 9600 };
        BaudBox.SelectedItem = 1200;
        FormatBox.ItemsSource = new[] { "8N1", "7E1", "8E1", "7N1" };
        FormatBox.SelectedIndex = 0;
        RefreshPorts();
        RestoreSerialChoices();
        if (AppSettings.Get("TNC_AUTOCONNECT") == "ON" && PortBox.SelectedItem is string)
            Opened += (_, _) => Dispatcher.UIThread.Post(Connect);

        foreach (var m in Modes)
        {
            var b = new Button { Content = m, Tag = TncModeTracker.FromCommand(m), Margin = new Avalonia.Thickness(0, 0, 4, 4) };
            b.Click += (_, _) => { _mode.Request(TncModeTracker.FromCommand(m)); Send(m); };
            ModePanel.Children.Insert(ModePanel.Children.Count - 1, b);
        }

        Log.Info("App started; log file: " + Log.FilePath);
        Append("Debug log file: " + Log.FilePath + "\n");

        _link.TextReceived += t => Dispatcher.UIThread.Post(() => Append(t));
        _link.FrameReceived += f => Dispatcher.UIThread.Post(() => AppendFrame(f));
        _link.Error += e => Dispatcher.UIThread.Post(() => { Append($"\n[error] {e}\n"); Disconnect(); });

        RefreshBtn.Click += (_, _) => RefreshPorts();
        ConnectBtn.Click += (_, _) => { if (_link.IsOpen) Disconnect(); else Connect(); };
        SendBtn.Click += (_, _) => SendInput();
        InputBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SendInput(); e.Handled = true; } };
        var rootContent = Content;
        Content = null;
        _scaler = new LayoutTransformControl { Child = rootContent as Control };
        Content = _scaler;
        ApplyScale(double.TryParse(AppSettings.Get("UI_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sc) ? sc : 1.0);

        AttentionBtn.Click += (_, _) => Send("");
        InitModeTracking();
        KissToggle.Click += async (_, _) =>
        {
            bool want = KissToggle.IsChecked == true;
            KissToggle.IsEnabled = false;
            if (!_link.IsOpen) { StatusText.Text = "Not connected"; SetKissUi(false); return; }
            if (want)
            {
                // The TNC may be in converse mode, where typed commands are echoed and
                // transmitted as text. Get a cmd: prompt with Ctrl-C before sending anything else.
                bool atPrompt = await System.Threading.Tasks.Task.Run(() =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        _link.SendControl(0x03);
                        if (_link.WaitFor("cmd:", 4000)) return true;
                    }
                    return false;
                });
                if (!atPrompt)
                {
                    Append("[No cmd: prompt after Ctrl-C - not enabling KISS. Check baud/parity (try 7E1) or power-cycle the TNC.]\n");
                    SetKissUi(false);
                    return;
                }
                // Same setup sequence HamRadioGames' pk232 profile uses before KISS ON.
                foreach (var cmd in new[] { "MONITOR 0", "HOST OFF", "AWLEN 8", "PARITY 0", "XFLOW OFF" })
                {
                    Append("» " + cmd + "\n");
                    bool ok = await System.Threading.Tasks.Task.Run(() =>
                    {
                        _link.SendLine(cmd);
                        return _link.WaitFor("cmd:", 15000);
                    });
                    if (!ok)
                    {
                        Append($"[No cmd: prompt after '{cmd}' - aborting KISS enable]\n");
                        SetKissUi(false);
                        return;
                    }
                }
                Append("» KISS ON\n");
                _link.SendLine("KISS ON");
                await System.Threading.Tasks.Task.Delay(2000); // TNC needs ~1 s; send nothing meanwhile
                _link.KissMode = true;
                Append("[KISS mode - incoming frames are decoded; sending uses APRS fields]\n");
            }
            else
            {
                Append("» KISS exit frame C0 FF C0\n");
                if (!await ExitKissAsync()) return;
            }
            SetKissUi(want);
        };
        PktConnectBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(ConnectCallBox.Text))
                Send("CONNECT " + ConnectCallBox.Text.Trim().ToUpperInvariant());
        };
        PktDisconnectBtn.Click += (_, _) => Send("DISCONNECT");

        SettingsBtn.Click += async (_, _) => await new SettingsWindow(_link, _gps, false, this).ShowDialog(this);
        AppSettingsBtn.Click += async (_, _) => await new SettingsWindow(_link, _gps, true, this).ShowDialog(this);

        InitBeaconing();
        Closing += (_, _) => { SaveWindowBounds(); _gps.Stop(); _link.Dispose(); };
        _link.KissDetected += () => Dispatcher.UIThread.Post(() => { SetKissUi(true); Append("[KISS frames detected - switched to KISS mode]\n"); });
        SetKissUi(false);
    }

    private LayoutTransformControl _scaler = null!;

    public void ClearLog() => LogBox.Inlines!.Clear();

    public void ApplyScale(double scale)
    {
        scale = Math.Clamp(scale, 0.75, 2.5);
        _scaler.LayoutTransform = new Avalonia.Media.ScaleTransform(scale, scale);
        AppSettings.Set("UI_SCALE", scale.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AppSettings.NotifyScale(scale);
    }

    public void ApplySize(double w, double h)
    {
        if (WindowState != Avalonia.Controls.WindowState.Normal) WindowState = Avalonia.Controls.WindowState.Normal;
        Width = Math.Max(600, w);
        Height = Math.Max(400, h);
    }

    public (double W, double H) CurrentSize => (Width, Height);

    private void RestoreWindowBounds()
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (!double.TryParse(AppSettings.Get("WINDOW_W"), System.Globalization.NumberStyles.Float, ci, out var w) ||
            !double.TryParse(AppSettings.Get("WINDOW_H"), System.Globalization.NumberStyles.Float, ci, out var h) ||
            w < 600 || h < 400)
            return;
        Width = w;
        Height = h;
        if (int.TryParse(AppSettings.Get("WINDOW_X"), out var x) && int.TryParse(AppSettings.Get("WINDOW_Y"), out var y))
        {
            WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.Manual;
            Position = new Avalonia.PixelPoint(x, y);
            // Fall back to the default placement if that spot is no longer on any screen.
            Opened += (_, _) =>
            {
                if (!System.Linq.Enumerable.Any(Screens.All, s => s.Bounds.Contains(Position)))
                    WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen;
            };
        }
        if (AppSettings.Get("WINDOW_STATE") == "Maximized") WindowState = Avalonia.Controls.WindowState.Maximized;
    }

    private void SaveWindowBounds()
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        AppSettings.Set("WINDOW_STATE", WindowState == Avalonia.Controls.WindowState.Maximized ? "Maximized" : "Normal");
        if (WindowState != Avalonia.Controls.WindowState.Normal) return;
        AppSettings.Set("WINDOW_W", Width.ToString(ci));
        AppSettings.Set("WINDOW_H", Height.ToString(ci));
        AppSettings.Set("WINDOW_X", Position.X.ToString());
        AppSettings.Set("WINDOW_Y", Position.Y.ToString());
    }

    private void RestoreSerialChoices()
    {
        var port = AppSettings.Get("TNC_PORT");
        if (!string.IsNullOrEmpty(port) && PortBox.ItemsSource is string[] ports && Array.IndexOf(ports, port) >= 0) PortBox.SelectedItem = port;
        if (int.TryParse(AppSettings.Get("TNC_BAUD"), out var baud) && Array.IndexOf(new[] { 300, 1200, 2400, 4800, 9600 }, baud) >= 0) BaudBox.SelectedItem = baud;
        var fmt = AppSettings.Get("TNC_FORMAT");
        if (Array.IndexOf(new[] { "8N1", "7E1", "8E1", "7N1" }, fmt) >= 0) FormatBox.SelectedItem = fmt;
    }

    private void RefreshPorts()
    {
        var ports = PakRattLink.PortNames();
        Array.Sort(ports);
        PortBox.ItemsSource = ports;
        if (ports.Length > 0) PortBox.SelectedIndex = 0;
    }

    private async void Connect()
    {
        if (PortBox.SelectedItem is not string port) { StatusText.Text = "Pick a port"; return; }
        var fmt = FormatBox.SelectedItem as string ?? "8N1";
        int bits = fmt[0] - '0';
        var parity = fmt[1] == 'E' ? Parity.Even : Parity.None;
        try
        {
            _link.Open(port, (int)(BaudBox.SelectedItem ?? 1200), bits, parity);
            AppSettings.Set("TNC_PORT", port);
            AppSettings.Set("TNC_BAUD", ((int)(BaudBox.SelectedItem ?? 1200)).ToString());
            AppSettings.Set("TNC_FORMAT", fmt);
            ConnectBtn.Content = "Disconnect";
            StatusText.Text = $"Connected {port} - detecting mode...";
            ConnectBtn.IsEnabled = false;
            _link.SendRaw("\r");
            await System.Threading.Tasks.Task.Run(() => _link.WaitFor("cmd:", 2500));
            if (!_link.IsOpen) return;

            if (_link.KissMode)
            {
                Append("[TNC is already in KISS mode - frames are being decoded]\n");
                StatusText.Text = $"Connected {port} - KISS mode (detected)";
            }
            else if (!_link.AnyRx)
            {
                // A KISS-mode TNC stays silent when sent a bare CR.
                _link.KissMode = true;
                Append("[No response to CR - assuming the TNC is already in KISS mode. Toggle KISS off to return to command mode.]\n");
                StatusText.Text = $"Connected {port} - KISS mode (assumed)";
            }
            else
            {
                StatusText.Text = $"Connected {port} - command mode";
                _mode.LeftPrompt();
                _link.SendLine("OPMODE");
                await System.Threading.Tasks.Task.Run(() => _link.WaitFor("cmd:", 2500));
                if (!_link.IsOpen) return;
                StatusText.Text = $"Connected {port} - {_mode}";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "Failed: " + ex.Message;
        }
        ConnectBtn.IsEnabled = true;
        SetKissUi(_link.KissMode);
    }

    private void Disconnect()
    {
        _link.Close();
        _mode.Reset();
        SetKissUi(false);
        ConnectBtn.Content = "Connect";
        StatusText.Text = "Disconnected";
    }

    /// <summary>Leaves KISS: two exit frames, then a serial BREAK as a last resort. Verified by waiting for cmd:.</summary>
    private async System.Threading.Tasks.Task<bool> ExitKissAsync()
    {
        bool exited = await System.Threading.Tasks.Task.Run(() =>
        {
            for (int i = 0; i < 4; i++)
            {
                if (i == 1)
                {
                    // A BREAK has been seen to un-stick a TNC that ignores the exit frame.
                    Log.Info("KISS exit frame ignored - trying BREAK");
                    _link.KissMode = false;
                    if (_link.SendBreakAndWait("cmd:", 4000)) return true;
                    continue;
                }
                _link.KissMode = true;
                _link.WaitForQuiet(800, 8000); // the exit frame is ignored while data is still streaming in
                _link.SendBytes(Kiss.ExitFrame);
                System.Threading.Thread.Sleep(1000);
                _link.KissMode = false;
                _link.SendRaw("\r");
                if (_link.WaitFor("cmd:", 2500)) return true;
            }
            return false;
        });
        if (!exited)
        {
            _link.KissMode = true;
            Append("[TNC did not leave KISS (frames and BREAK failed). Press Emergency Stop to retry, or power-cycle the TNC.]\n");
            SetKissUi(true);
        }
        return exited;
    }

    private void SetKissUi(bool on)
    {
        bool connected = _link.IsOpen;
        KissToggle.IsChecked = on;
        KissToggle.IsEnabled = connected;
        InputBox.IsEnabled = connected;
        SendBtn.IsEnabled = connected;
        foreach (var c in ModePanel.Children)
            if (c != KissToggle) c.IsEnabled = connected && !on;
        foreach (var c in new Control[] { AttentionBtn, CmdModeBtn, ConverseBtn, RcveBtn, XmitBtn, StopTxBtn, EmergencyBtn,
                     ConnectCallBox, PktConnectBtn, PktDisconnectBtn })
            c.IsEnabled = connected && !on;
        EmergencyBtn.IsEnabled = connected; // always available: in KISS it breaks out
        SettingsBtn.IsEnabled = true;
        UpdateModeUi();
    }

    private void SendInput()
    {
        var text = InputBox.Text ?? "";
        if (_link.KissMode) { SendAprs(text); InputBox.Text = ""; return; }
        if (_mode.Effective == TncMode.Morse && AutoMorseCheck.IsChecked == true && text.Trim().Length > 0 && !text.StartsWith('/') && !_morseSending && !_actionRunning)
        {
            _ = SendMorseMessage(text.Trim());
            InputBox.Text = "";
            return;
        }
        if (text.StartsWith('/') && AutoMorseCheck.IsChecked == true) text = text[1..];
        if (CmdOnlyCheck.IsChecked == true) Send(text);
        else if (_link.IsOpen) { Append("» " + text); _link.SendRaw(text); }
        InputBox.Text = "";
    }

    private int _msgId;

    private void SendAprs(string text)
    {
        var call = MyCallBox.Text?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(call) || string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "Enter your call and some text";
            return;
        }
        var path = (PathBox.Text ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var to = ToBox.Text?.Trim().ToUpperInvariant();
        string info = string.IsNullOrEmpty(to)
            ? ">" + text
            : $":{to.PadRight(9)}:{text}{{{++_msgId}";
        var frame = Kiss.BuildUiFrame(call, "APRS", path, info);
        _link.SendBytes(Kiss.Wrap(frame));
        Append($"» TX {call}>APRS{(path.Length > 0 ? "," + string.Join(",", path) : "")}:{info}\n", Brushes.Cyan, true);
        if (!string.IsNullOrEmpty(to)) TrackSent(_msgId, to, info);
    }

    private async void TrackSent(int id, string to, string info)
    {
        var msg = new SentMsg { Id = id, To = to, Info = info };
        _sent.Add(msg);
        if (_sent.Count > 50) _sent.RemoveAt(0);
        await System.Threading.Tasks.Task.Delay(30000);
        if (!msg.Echoed && !msg.Acked)
            Append($"   ⚠ no echo or ack heard for message {id} after 30 s\n", Brushes.Gray);
    }

    private async void TrackBeacon(string info)
    {
        var msg = new SentMsg { Info = info };
        _sent.Add(msg);
        if (_sent.Count > 50) _sent.RemoveAt(0);
        await System.Threading.Tasks.Task.Delay(30000);
        if (!msg.Echoed)
            Append("   ? beacon not heard back from a digipeater after 30 s\n", Brushes.Gray);
    }

    private void Send(string text)
    {
        if (_link.KissMode) { StatusText.Text = "In KISS mode - turn KISS off for commands"; return; }
        if (!_link.IsOpen) { StatusText.Text = "Not connected"; return; }
        Append("» " + text + "\n");
        _mode.LeftPrompt();
        _link.SendLine(text);
    }

    private void Append(string text, IBrush? brush = null, bool bold = false)
    {
        var run = new Run(text.Replace("\b", ""));
        if (brush != null) run.Foreground = brush;
        if (bold) run.FontWeight = FontWeight.Bold;
        LogBox.Inlines!.Add(run);
        if (LogBox.Inlines.Count > 3000) LogBox.Inlines.RemoveRange(0, 1000);
        LogScroll.ScrollToEnd();
    }

    private sealed class SentMsg
    {
        public int Id;
        public string Info = "";
        public string To = "";
        public bool Echoed, Acked;
    }

    private readonly System.Collections.Generic.List<SentMsg> _sent = new();

    private static string BaseCall(string c) => c.Trim().ToUpperInvariant().Split('-')[0];

    private void AppendFrame(byte[] f)
    {
        var text = Kiss.FormatFrame(f) + "\n";
        var line = text.TrimEnd();
        var call = (MyCallBox.Text ?? "").Trim().ToUpperInvariant();
        var baseCall = BaseCall(call);
        int colon = line.IndexOf(':');
        var header = colon > 0 ? line[..colon] : line;
        var info = colon > 0 ? line[(colon + 1)..] : "";
        int gt = header.IndexOf('>');
        var src = gt > 0 ? header[..gt] : "";

        // Digipeated copy of one of our own transmissions.
        if (call.Length > 0 && src.Equals(call, StringComparison.OrdinalIgnoreCase))
        {
            var msg = _sent.FindLast(m => m.Info == info);
            if (msg != null)
            {
                var via = "";
                foreach (var h in header[(gt + 1)..].Split(','))
                    if (h.EndsWith('*')) via = h.TrimEnd('*');
                Append(text, Brushes.Orange, true);
                if (!msg.Echoed && via.Length > 0)
                {
                    msg.Echoed = true;
                    Append($"   ↩ heard on air via {via}\n", Brushes.Orange);
                }
                return;
            }
        }

        // Message addressed to us (any SSID).
        var m2 = baseCall.Length > 0
            ? Regex.Match(info, @"^:" + Regex.Escape(baseCall) + @"(-\d{1,2})?\s*:(.*)$")
            : Match.Empty;
        if (m2.Success)
        {
            Append(text, Brushes.DodgerBlue, true);
            var body = m2.Groups[2].Value;
            var ack = Regex.Match(body, @"^ack(\w+)$");
            if (ack.Success && int.TryParse(ack.Groups[1].Value, out var id))
            {
                var msg = _sent.Find(m => m.Id == id && !m.Acked && BaseCall(m.To) == BaseCall(src));
                if (msg != null)
                {
                    msg.Acked = true;
                    Append($"   ✔ delivered (ack{id} from {src})\n", Brushes.LimeGreen, true);
                }
            }
            return;
        }
        Append(text);
    }
}


