using Avalonia.Controls.Documents;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace PackRattTerminal;

public sealed record SettingDef(string Name, string Group, string Desc, bool OnOff = false, string? Warn = null,
    bool App = false, string[]? Choices = null);

public sealed class SettingsWindow : Window
{
    private static readonly SettingDef[] Catalog =
    {
        // Station
        new("MYCALL", "Station", "Your callsign (with SSID, e.g. KF7YEM-7). Used as the source of every packet the TNC sends."),
        new("MYALIAS", "Station", "An alternate call the TNC also answers to, e.g. for digipeating."),
        new("BTEXT", "Station", "The text sent in each beacon."),
        new("BEACON", "Station", "Beacon timing, e.g. EVERY 10 (units of 10 s) or AFTER n. 0 turns beaconing off."),
        new("CTEXT", "Station", "Greeting text sent to stations that connect to you."),
        new("CMSG", "Station", "Send the connect text (CTEXT) to incoming connections.", true),

        // Transmit control
        new("XMITOK", "Transmit", "Software transmit inhibit. OFF disables the PTT line in every mode, so you can test the app without keying the radio.", true,
            "With XMITOK OFF the TNC will never key the transmitter."),
        new("MOPTT", "Transmit", "Morse only: key the PTT line while sending Morse. XMITOK must also be ON.", true),

        // Packet / VHF
        new("UNPROTO", "Packet / VHF", "Destination and digipeater path for unconnected (UI) packets, e.g. CQ VIA WIDE1-1."),
        new("MONITOR", "Packet / VHF", "Which packets are shown as text (0 = none). Keep at 0 for KISS use; monitor text can flood a 1200-baud link."),
        new("MSTAMP", "Packet / VHF", "Put a time stamp on monitored packets.", true),
        new("CONSTAMP", "Packet / VHF", "Time-stamp connect and disconnect messages. Only useful once the TNC clock is set.", true),
        new("DAYSTAMP", "Packet / VHF", "Include the date, not just the time, in time stamps. Only useful once the TNC clock is set.", true),
        new("TXDELAY", "Packet / VHF", "Delay between keying the transmitter and sending data, in 10 ms units. Too low and the start of the packet is lost."),
        new("PERSIST", "Packet / VHF", "How aggressively the TNC grabs a free channel (0-255). Lower is more polite."),
        new("SLOTTIME", "Packet / VHF", "Time between channel-busy checks, in 10 ms units."),
        new("DWAIT", "Packet / VHF", "Wait after the channel goes quiet before transmitting, in 10 ms units."),
        new("PACLEN", "Packet / VHF", "Maximum bytes in one packet's data field."),
        new("MAXFRAME", "Packet / VHF", "Number of unacknowledged packets allowed in flight (1-7)."),
        new("FRACK", "Packet / VHF", "Seconds to wait for an acknowledgement before resending."),
        new("RETRY", "Packet / VHF", "How many times to resend before giving up on a connection."),
        new("RESPTIME", "Packet / VHF", "Minimum delay before sending an acknowledgement, in 100 ms units."),
        new("HBAUD", "Packet / VHF", "Radio-side packet speed in baud: 300 for HF, 1200 for VHF."),
        new("DIGIPEAT", "Packet / VHF", "Let the TNC repeat packets for others.", true),
        new("TRACE", "Packet / VHF", "Show the full frame header for monitored packets.", true),
        new("CONMODE", "Packet / VHF", "What happens when you connect: CONVERS sends your typing as text lines, TRANS sends it as-is (transparent).", Choices: new[] { "CONVERS", "TRANS" }),
        new("CBELL", "Packet / VHF", "Ring the terminal bell when a connection is made or lost.", true),
        new("HID", "Packet / VHF", "Send an ID beacon every 9.5 minutes while the TNC is transmitting.", true),
        new("SQUELCH", "Packet / VHF", "Use the radio's squelch line for carrier detect. Only works if the black squelch wire is connected.", true),

        // HF modes
        new("MSPEED", "HF modes", "Morse speed in words per minute."),
        new("EAS", "HF modes", "Echo As Sent: typed characters are echoed only when they are actually sent over the air. Used by Auto TX (Morse); the app turns it on for each send.", true),
        new("WORDOUT", "HF modes", "Morse: send a word only once it is complete (after you type a space), so you can still edit the word you are typing.", true),
        new("ABAUD", "HF modes", "ASCII speed in baud on HF."),
        new("RBAUD", "HF modes", "Baudot (RTTY) speed in baud."),
        new("RXREV", "HF modes", "Reverse the receive tones (Baudot/ASCII). Turn on if RTTY decodes as garbage because the sideband is inverted.", true),
        new("TXREV", "HF modes", "Reverse the transmit tones (Baudot/ASCII). Match this to the other station's setting.", true),
        new("WIDESHFT", "HF modes", "Use 850 Hz shift instead of 170 Hz for Baudot/ASCII.", true),
        new("USOS", "HF modes", "Baudot: after a space, treat following letters-case characters as letters (unshift on space).", true),
        new("ACRRTTY", "HF modes", "Baudot/ASCII: automatically insert a carriage return after this many characters per line (0 disables)."),
        new("ARQTMO", "HF modes", "AMTOR ARQ timeout in seconds."),
        new("MYSELCAL", "HF modes", "Your AMTOR selective-call identifier."),

        // Terminal
        new("AWLEN", "Serial", "Bits per character on the terminal link (7 or 8). KISS needs 8.", false,
            "Changing this can break the serial link."),
        new("PARITY", "Serial", "Terminal parity: 0 none, 1 odd, 2 even, 3 mark. KISS needs 0.", false,
            "Changing this can break the serial link."),
        new("XFLOW", "Serial", "XON/XOFF flow control on the terminal link. Turn off for KISS.", true),
        new("FLOW", "Serial", "Pause output while you are typing.", true),
        new("ECHO", "Serial", "Echo typed characters back to the terminal.", true),
        new("CR", "Serial", "Add a carriage return at the end of each packet line.", true),

        // App only (stored by this app, never sent to the TNC)
        new("TNC_AUTOCONNECT", "General", "Connect to the TNC automatically when the app starts, using the last port, baud and data/parity format you connected with. Off = press Connect yourself.", App: true, Choices: new[] { "ON", "OFF" }),
        new("GPS_SOURCE", GpsGroup, "Where your position comes from: Off, Serial GPS (an NMEA GPS module on a COM port), or a Fixed position you type below.",
            App: true, Choices: new[] { "Off", "Serial GPS", "Fixed" }),
        new("GPS_PORT", GpsGroup, "COM port of the GPS module (Serial GPS only). Must be different from the TNC's port.", App: true),
        new("GPS_BAUD", GpsGroup, "Baud rate of the GPS module (most modules use 4800 or 9600).",
            App: true, Choices: new[] { "4800", "9600", "19200", "38400", "57600", "115200" }),
        new("GPS_AUTOCONNECT", GpsGroup, "Connect to the GPS module automatically when the app starts, using the port and baud above. Off = connect manually with the Connect GPS button.", App: true, Choices: new[] { "ON", "OFF" }),
        new("LATITUDE", GpsGroup, "Latitude in decimal degrees (north positive). Shows the live GPS fix when the source is Serial GPS; editable when Fixed.", App: true),
        new("LONGITUDE", GpsGroup, "Longitude in decimal degrees (east positive). Shows the live GPS fix when the source is Serial GPS; editable when Fixed.", App: true),
        new("BEACON_MINUTES", BeaconGroup, "Minutes between position beacons. Beaconing is switched on from the main window.", App: true),
        new("BEACON_PATH", BeaconGroup, "Digipeater path for position beacons, e.g. WIDE1-1.", App: true),
        new("SYMBOL", BeaconGroup, "APRS symbol table and code, e.g. /> (car), /- (house), /[ (person).", App: true),
        new("BEACON_COMMENT", BeaconGroup, "Comment text sent with each position beacon.", App: true),
        new("CONFIRM_TX", BeaconGroup, "Ask for confirmation each time location beaconing is switched on.", App: true, Choices: new[] { "ON", "OFF" }),
    };

    private const string GpsGroup = "GPS / Location";
    private const string BeaconGroup = "Beaconing";
    private readonly bool _appMode;

    private sealed class Row
    {
        public SettingDef Def = null!;
        public TextBox? Text;
        public ToggleSwitch? Toggle;
        public ComboBox? Combo;
        public TextBlock Status = null!;
        public TextBlock Marker = null!;
        public Border Cell = null!;
        public string Original = "";
        public bool Loaded;
        public bool Supported = true;
        public bool Failed;
        public bool Live;

        public string Value
        {
            get => Toggle != null ? (Toggle.IsChecked == true ? "ON" : "OFF") : (Text != null ? Text.Text : Combo?.SelectedItem as string) ?? "";
            set
            {
                if (Toggle != null) Toggle.IsChecked = Same(value, "ON");
                else if (Text != null) Text.Text = value;
                else if (Combo != null)
                {
                    var match = Combo.Items.OfType<string>().FirstOrDefault(i => Same(i, value));
                    if (match == null && Combo.ItemsSource is List<string> list) { list.Add(value); Combo.ItemsSource = null; Combo.ItemsSource = list; match = value; }
                    Combo.SelectedItem = match ?? value.ToUpperInvariant();
                }
            }
        }

        public bool Pending => Loaded && Supported && !Same(Value, Original);
    }

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static readonly IBrush Blue = Brushes.DodgerBlue;
    private static readonly IBrush PendingBg = new SolidColorBrush(Color.FromArgb(60, 30, 144, 255));

    private readonly PacRatLink _link;
    private readonly GpsService _gps;
    private readonly TextBlock _gpsStatus = new() { FontWeight = FontWeight.Bold, Margin = new Thickness(4, 2) };
    private readonly Avalonia.Threading.DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Row> _rows = new();
    private readonly Button _readBtn = new() { Content = "Read from TNC" };
    private readonly Button _applyBtn = new() { Content = "Apply" };
    private readonly Button _revertBtn = new() { Content = "Revert" };
    private readonly Button _closeBtn = new() { Content = "Close" };
    private readonly TextBlock _summary = new() { VerticalAlignment = VerticalAlignment.Center };
    private bool _busy;
    private bool _closed;

    public SettingsWindow(PacRatLink link, GpsService gps, bool appMode, MainWindow main)
    {
        _appMode = appMode;
        _link = link;
        _gps = gps;
        Title = appMode ? "App settings" : "TNC settings";
        Width = 940;
        Height = 680;

        var tabs = new TabControl();
        foreach (var group in Catalog.Where(d => d.App == appMode && d.Group != "General").GroupBy(d => d.Group))
        {
            var panel = new StackPanel { Margin = new Thickness(8), Spacing = 6 };
            if (group.Key == GpsGroup)
            {
                panel.Children.Add(_gpsStatus);
                var detect = new Button { Content = "Detect GPS baud rate", HorizontalAlignment = HorizontalAlignment.Left };
                detect.Click += async (_, _) => await DetectGps(detect);
                panel.Children.Add(detect);
            }
            foreach (var def in group) panel.Children.Add(BuildRow(def));
            tabs.Items.Add(new TabItem { Header = group.Key, Content = new ScrollViewer { Content = panel } });
        }
        if (appMode) tabs.Items.Insert(0, new TabItem { Header = "General", Content = new ScrollViewer { Content = BuildGeneral(main) } });

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8) };
        if (!appMode) bar.Children.Add(_readBtn);
        if (appMode) _applyBtn.Content = "Save";
        bar.Children.Add(_applyBtn);
        bar.Children.Add(_revertBtn);
        bar.Children.Add(_closeBtn);
        bar.Children.Add(_summary);

        var legend = new TextBlock { Margin = new Thickness(8, 0, 8, 4), TextWrapping = TextWrapping.Wrap };
        legend.Inlines!.Add(new Run("Blue") { Foreground = new SolidColorBrush(Color.Parse("#3D8BFF")), FontWeight = FontWeight.Bold });
        legend.Inlines.Add(new Run(appMode ? " = changed, not yet saved." : " = edited, not yet sent to the TNC.  "));
        if (!appMode) legend.Inlines.Add(new Run("Red") { Foreground = Brushes.Red, FontWeight = FontWeight.Bold });
        if (!appMode) legend.Inlines.Add(new Run(" = the TNC rejected it or did not take it.  White = matches the TNC."));

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(legend, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(legend);
        root.Children.Add(tabs);
        double sc = double.TryParse(AppSettings.Get("UI_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 1.0;
        var scaler = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(sc, sc) };
        Content = scaler;
        double applied = sc;
        if (sc > 1) { Width *= sc; Height *= sc; }
        Action<double> onScale = ns =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                scaler.LayoutTransform = new ScaleTransform(ns, ns);
                if (ns > applied) { Width *= ns / applied; Height *= ns / applied; }
                applied = ns;
            });
        };
        AppSettings.ScaleChanged += onScale;
        Closed += (_, _) => AppSettings.ScaleChanged -= onScale;

        _readBtn.Click += async (_, _) => await ReadAll();
        _applyBtn.Click += async (_, _) => await Apply();
        _revertBtn.Click += (_, _) => { foreach (var r in _rows.Where(r => r.Loaded)) { r.Value = r.Original; Refresh(r); } UpdateSummary(); };
        _closeBtn.Click += (_, _) => Close();
        Closing += (_, _) => { _closed = true; _liveTimer.Stop(); };
        Opened += async (_, _) => { _liveTimer.Start(); await ReadAll(); };
        _liveTimer.Tick += (_, _) => UpdateLive();
        UpdateSummary();
    }

    private Control BuildGeneral(MainWindow main)
    {
        var panel = new StackPanel { Margin = new Thickness(8), Spacing = 10 };
        foreach (var def in Catalog.Where(d => d.Group == "General")) panel.Children.Add(BuildRow(def));
        panel.Children.Add(new TextBlock { Text = "Display (changes apply immediately)", FontWeight = FontWeight.Bold });

        var scales = new[] { 75, 90, 100, 110, 125, 150, 175, 200, 250 };
        double cur = double.TryParse(AppSettings.Get("UI_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 1.0;
        var scaleBox = new ComboBox { Width = 110, ItemsSource = scales.Select(s => s + "%").ToList() };
        scaleBox.SelectedItem = scales.OrderBy(s => Math.Abs(s - cur * 100)).First() + "%";
        scaleBox.SelectionChanged += (_, _) =>
        {
            if (scaleBox.SelectedItem is string t && int.TryParse(t.TrimEnd('%'), out var pct)) main.ApplyScale(pct / 100.0);
        };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            { new TextBlock { Text = "App scale (text and controls)", Width = 220, VerticalAlignment = VerticalAlignment.Center }, scaleBox } });
        panel.Children.Add(new TextBlock { Text = "Scale applies to all windows immediately.", Opacity = 0.7, TextWrapping = TextWrapping.Wrap });

        var (cw, ch) = main.CurrentSize;
        var wBox = new NumericUpDown { Value = (decimal)Math.Round(cw), Minimum = 600, Maximum = 6000, Increment = 20, FormatString = "0", Width = 140 };
        var hBox = new NumericUpDown { Value = (decimal)Math.Round(ch), Minimum = 400, Maximum = 4000, Increment = 20, FormatString = "0", Width = 140 };
        var setSize = new Button { Content = "Set window size" };
        var useCurrent = new Button { Content = "Use current size" };
        setSize.Click += (_, _) => main.ApplySize((double)(wBox.Value ?? 1043), (double)(hBox.Value ?? 734));
        useCurrent.Click += (_, _) => { var (w, h) = main.CurrentSize; wBox.Value = (decimal)Math.Round(w); hBox.Value = (decimal)Math.Round(h); };
        panel.Children.Add(new TextBlock { Text = "Window size", FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            { new TextBlock { Text = "Width", VerticalAlignment = VerticalAlignment.Center }, wBox,
              new TextBlock { Text = "Height", VerticalAlignment = VerticalAlignment.Center }, hBox } });
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { setSize, useCurrent } });
        panel.Children.Add(new TextBlock { Text = "The size is remembered when you close the app.", Opacity = 0.7 });

        panel.Children.Add(new TextBlock { Text = "Message window", FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 0) });
        var clear = new Button { Content = "Clear log", HorizontalAlignment = HorizontalAlignment.Left };
        clear.Click += (_, _) => main.ClearLog();
        panel.Children.Add(clear);
        return panel;
    }

    private Control BuildRow(SettingDef def)
    {
        var row = new Row { Def = def };
        var name = new TextBlock { Text = def.Name, FontWeight = FontWeight.Bold, Width = 100, VerticalAlignment = VerticalAlignment.Center };

        Control editor;
        if (def.App && def.Choices is { Length: 2 } ch && ch[0] == "ON" && ch[1] == "OFF")
        {
            row.Toggle = new ToggleSwitch { OnContent = "ON", OffContent = "OFF", IsEnabled = false };
            row.Toggle.IsCheckedChanged += (_, _) => Refresh(row);
            editor = row.Toggle;
        }
        else if (def.OnOff || def.Choices != null || def.Name == "GPS_PORT")
        {
            var items = new List<string>(def.Choices ?? (def.Name == "GPS_PORT"
                ? new[] { "" }.Concat(System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase)).ToArray()
                : new[] { "ON", "OFF" }));
            row.Combo = new ComboBox { ItemsSource = items, Width = 160, IsEnabled = false };
            row.Combo.SelectionChanged += (_, _) => Refresh(row);
            editor = row.Combo;
        }
        else
        {
            row.Text = new TextBox { Width = 160, IsEnabled = false };
            row.Text.TextChanged += (_, _) => Refresh(row);
            editor = row.Text;
        }

        row.Marker = new TextBlock { Text = "", Width = 18, Foreground = Blue, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Status = new TextBlock { Text = "", Width = 150, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
        var desc = new TextBlock
        {
            Text = def.Desc + (def.Warn != null ? "  ⚠ " + def.Warn : ""),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.85,
        };

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(def.App ? "150,160,18,*" : "100,160,18,150,*"),
            ColumnSpacing = 6,
        };
        if (def.App) name.Width = 150;
        Grid.SetColumn(name, 0); Grid.SetColumn(editor, 1); Grid.SetColumn(row.Marker, 2);
        Grid.SetColumn(row.Status, 3); Grid.SetColumn(desc, def.App ? 3 : 4);
        grid.Children.Add(name); grid.Children.Add(editor); grid.Children.Add(row.Marker);
        if (!def.App) grid.Children.Add(row.Status);
        grid.Children.Add(desc);

        row.Cell = new Border { Padding = new Thickness(4), Child = grid };
        _rows.Add(row);
        return row.Cell;
    }

    private void Refresh(Row r)
    {
        Control? ed = (Control?)r.Text ?? (Control?)r.Combo ?? r.Toggle;
        if (ed == null) return;
        bool pending = r.Pending;
        r.Marker.Text = pending ? "●" : "";
        if (r.Failed)
        {
            r.Marker.Text = "●";
            r.Marker.Foreground = Brushes.Red;
        }
        else
        {
            r.Marker.Foreground = Blue;
        }

        if (r.Text != null)
        {
            if (pending) { r.Text.Background = PendingBg; r.Text.BorderBrush = Blue; }
            else { r.Text.ClearValue(TemplatedControl_Background); r.Text.ClearValue(TextBox.BorderBrushProperty); }
            if (r.Failed) r.Text.BorderBrush = Brushes.Red;
        }
        else if (r.Combo != null)
        {
            if (pending) { r.Combo.Background = PendingBg; r.Combo.BorderBrush = Blue; }
            else { r.Combo.ClearValue(TemplatedControl_Background); r.Combo.ClearValue(ComboBox.BorderBrushProperty); }
            if (r.Failed) r.Combo.BorderBrush = Brushes.Red;
        }
        UpdateSummary();
    }

    private static readonly AvaloniaProperty TemplatedControl_Background = Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty;

    private string? _detectMsg;

    private async Task DetectGps(Button btn)
    {
        var port = _rows.First(r => r.Def.Name == "GPS_PORT").Value;
        if (string.IsNullOrWhiteSpace(port)) { _detectMsg = "Pick the GPS COM port first."; return; }
        btn.IsEnabled = false;
        _gps.Stop();
        _detectMsg = $"Detecting baud on {port} (trying common rates)...";
        var baud = await GpsService.DetectBaudAsync(port, GpsService.CommonBauds);
        if (_closed) return;
        if (baud is int b)
        {
            _rows.First(r => r.Def.Name == "GPS_BAUD").Value = b.ToString();
            _detectMsg = $"Found GPS on {port} at {b} baud. Click Apply, then Connect GPS on the main window.";
        }
        else
        {
            _detectMsg = $"No GPS data on {port} at the common baud rates. Check the port, or try another baud manually.";
        }
        btn.IsEnabled = true;
    }

    private void UpdateLive()
    {
        var src = _rows.FirstOrDefault(r => r.Def.Name == "GPS_SOURCE");
        if (src == null || !src.Loaded) return;
        bool live = Same(src.Value, "Serial GPS");
        bool applied = _gps.IsRunning;
        var fix = live ? _gps.FreshFix : null;

        _gpsStatus.Text = live
            ? (_gps.IsRunning ? "GPS: " + _gps.Status : "GPS not connected - use Connect GPS on the main window")
            : Same(src.Value, "Fixed") ? "Using the fixed position below." : "GPS is off.";
        if (_gps.FreshFix != null && applied) _detectMsg = null;
        if (_detectMsg != null) _gpsStatus.Text = _detectMsg;

        foreach (var r in _rows.Where(r => r.Def.Name is "LATITUDE" or "LONGITUDE"))
        {
            if (live)
            {
                r.Live = true;
                r.Loaded = false;
                SetEnabled(r, false);
                r.Value = fix is { } f ? (r.Def.Name == "LATITUDE" ? f.Lat : f.Lon).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) : "";
                r.Status.Text = "";
                Refresh(r);
            }
            else if (r.Live)
            {
                r.Live = false;
                r.Loaded = true;
                r.Original = AppSettings.Get(r.Def.Name);
                r.Value = r.Original;
                SetEnabled(r, true);
                Refresh(r);
            }
        }
    }

    private void UpdateSummary()
    {
        int n = _rows.Count(r => r.Pending);
        _summary.Text = _busy ? "Working..." : n == 0 ? "No changes pending" : $"{n} change{(n == 1 ? "" : "s")} pending";
        _applyBtn.IsEnabled = !_busy && n > 0;
        _revertBtn.IsEnabled = !_busy && n > 0;
        _readBtn.IsEnabled = !_busy;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateSummary();
    }

    private static string? ParseValue(string name, string reply, out bool bad)
    {
        bad = false;
        string? found = null;
        foreach (var raw in reply.Split('\n'))
        {
            var line = raw.Replace("cmd:", "").Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("?") || line.Contains("BAD", StringComparison.OrdinalIgnoreCase)
                || line.Contains("***", StringComparison.Ordinal))
            {
                bad = true;
                continue;
            }
            var m = Regex.Match(line, @"^" + Regex.Escape(name) + @"\b\s*(.*)$", RegexOptions.IgnoreCase);
            // The TNC appends explanations such as "(300 msec.)"; keep only the value itself.
            if (m.Success) found = Regex.Replace(m.Groups[1].Value, @"\s*\([^)]*\)\s*$", "").Trim();
        }
        return bad ? null : found;
    }

    private async Task ReadAll()
    {
        if (_busy) return;
        SetBusy(true);
        int i = 0;
        foreach (var r in _rows)
        {
            if (_closed) break;
            i++;
            _summary.Text = $"Reading {i}/{_rows.Count}...";
            if (r.Def.App)
            {
                var v = AppSettings.Get(r.Def.Name);
                r.Supported = r.Loaded = true;
                r.Failed = false;
                r.Original = v;
                r.Value = v;
                SetEnabled(r, true);
                r.Status.Text = "";
                Refresh(r);
                continue;
            }
            if (!_link.IsOpen || _link.KissMode)
            {
                r.Loaded = false;
                SetEnabled(r, false);
                r.Status.Text = _link.IsOpen ? "turn KISS off to edit" : "connect to the TNC to edit";
                Refresh(r);
                continue;
            }
            var reply = await Task.Run(() => _link.Transact(r.Def.Name, 2000));
            var value = ParseValue(r.Def.Name, reply, out bool bad);
            r.Failed = false;
            if (value != null)
            {
                r.Supported = true;
                r.Loaded = true;
                r.Original = value;
                r.Value = value;
                SetEnabled(r, true);
                r.Status.Text = "";
            }
            else
            {
                r.Supported = false;
                r.Loaded = false;
                SetEnabled(r, false);
                r.Status.Text = bad ? "not supported by this TNC" : "no answer";
            }
            Refresh(r);
        }
        SetBusy(false);
    }

    private static void SetEnabled(Row r, bool on)
    {
        if (r.Text != null) r.Text.IsEnabled = on;
        if (r.Combo != null) r.Combo.IsEnabled = on;
        if (r.Toggle != null) r.Toggle.IsEnabled = on;
    }

    private async Task<bool> ConfirmReconnect(string names)
    {
        var yes = new Button { Content = "Apply anyway", IsDefault = true };
        var no = new Button { Content = "Cancel", IsCancel = true };
        var win = new Window
        {
            Title = "Reconnect required",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text = $"Changing {names} alters the serial link format of the TNC. After it is applied, the TNC will no longer match the COM port settings here, so you must disconnect and reconnect with the matching Format (data bits / parity) on the main window.",
                    },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
                },
            },
        };
        yes.Click += (_, _) => win.Close(true);
        no.Click += (_, _) => win.Close(false);
        return await win.ShowDialog<bool>(this);
    }

    private async Task Apply()
    {
        if (_busy) return;
        var pending = _rows.Where(r => r.Pending).ToList();
        if (pending.Count == 0) return;
        var linkRows = pending.Where(r => !r.Def.App && r.Def.Name is "AWLEN" or "PARITY").Select(r => r.Def.Name).ToList();
        if (linkRows.Count > 0 && !await ConfirmReconnect(string.Join(", ", linkRows))) return;
        SetBusy(true);
        int ok = 0, fail = 0;
        foreach (var r in pending)
        {
            if (_closed) break;
            var wanted = r.Value.Trim();
            _summary.Text = $"Writing {r.Def.Name}...";
            if (r.Def.App)
            {
                AppSettings.Set(r.Def.Name, wanted);
                r.Original = wanted;
                r.Failed = false;
                r.Status.Text = "";
                ok++;
                Refresh(r);
                continue;
            }
            if (!_link.IsOpen || _link.KissMode) break;
            var writeReply = await Task.Run(() => _link.Transact($"{r.Def.Name} {(wanted.Length == 0 ? "%" : wanted)}", 3000));
            ParseValue(r.Def.Name, writeReply, out bool rejected);
            var readBack = await Task.Run(() => _link.Transact(r.Def.Name, 2000));
            var now = ParseValue(r.Def.Name, readBack, out _);

            if (!rejected && now != null && Same(now, wanted))
            {
                r.Original = now;
                r.Failed = false;
                r.Status.Text = "saved";
                ok++;
            }
            else
            {
                r.Failed = true;
                if (now != null) r.Original = now;
                r.Status.Text = rejected ? "TNC rejected the value" : $"TNC now reports: {now ?? "?"}";
                fail++;
            }
            Refresh(r);
        }
        SetBusy(false);
        _summary.Text = fail == 0 ? $"Applied {ok} setting{(ok == 1 ? "" : "s")}" : $"{ok} applied, {fail} failed (red)";
        if (pending.Any(r => r.Def.App)) AppSettings.NotifyChanged();
        if (linkRows.Count > 0 && !_closed) _summary.Text += " - reconnect the COM port";
    }
}



