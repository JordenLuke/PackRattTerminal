using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace PackRattTerminal;

public partial class MainWindow
{
    private readonly GpsService _gps = new();
    private volatile bool _nmeaOn;
    private readonly DispatcherTimer _beaconTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _nextBeacon = DateTime.MaxValue;

    private void InitBeaconing()
    {
        BeaconToggle.Click += async (_, _) => await OnBeaconToggle();
        GpsConnectBtn.Click += (_, _) => ToggleGpsConnection();
        NmeaMonitor.IsCheckedChanged += (_, _) =>
        {
            _nmeaOn = NmeaMonitor.IsChecked == true;
            if (NmeaMonitor.IsChecked == true)
                Append(_gps.IsRunning ? "[NMEA monitor on - raw GPS sentences follow]\n" : "[NMEA monitor on - GPS not connected, click Connect GPS]\n", Brushes.Gold);
            else
                Append("[NMEA monitor off]\n", Brushes.Gold);
        };
        _gps.LineReceived += l => { if (_nmeaOn) Dispatcher.UIThread.Post(() => Append(l + "\n", Brushes.MediumPurple)); };
        _beaconTimer.Tick += (_, _) => BeaconTick();
        _beaconTimer.Start();
        AppSettings.Changed += () => Dispatcher.UIThread.Post(ApplyGpsSettings);
        ApplyGpsSettings();
        if (AppSettings.Get("GPS_AUTOCONNECT") == "ON" && AppSettings.Get("GPS_SOURCE") == "Serial GPS") ConnectGps();
    }

    private static bool HasPositionSource() =>
        AppSettings.Get("GPS_SOURCE") is "Serial GPS" or "Fixed";

    private void ToggleGpsConnection()
    {
        if (_gps.IsRunning) _gps.Stop(); else ConnectGps();
        ApplyGpsSettings();
    }

    private void ConnectGps()
    {
        var port = AppSettings.Get("GPS_PORT");
        if (_link.IsOpen && string.Equals(port, PortBox.SelectedItem as string, StringComparison.OrdinalIgnoreCase))
        {
            BeaconStatus.Text = "GPS port is the same as the TNC port";
            return;
        }
        int.TryParse(AppSettings.Get("GPS_BAUD"), out var baud);
        _gps.Start(port, baud > 0 ? baud : 4800);
        ApplyGpsSettings();
    }

    private void ApplyGpsSettings()
    {
        bool serial = AppSettings.Get("GPS_SOURCE") == "Serial GPS";
        if (!serial && _gps.IsRunning) _gps.Stop();

        GpsConnectBtn.IsEnabled = serial;
        GpsConnectBtn.Content = _gps.IsRunning ? "Disconnect GPS" : "Connect GPS";

        bool ok = HasPositionSource();
        BeaconToggle.IsEnabled = ok;
        if (!ok)
        {
            BeaconToggle.IsChecked = false;
            SetBeaconing(false);
            BeaconStatus.Text = "Set a GPS source in Settings to enable";
        }
        else if (BeaconToggle.IsChecked != true)
        {
            BeaconStatus.Text = "Ready. Switch beaconing on to transmit your position.";
        }
    }

    private async Task OnBeaconToggle()
    {
        if (BeaconToggle.IsChecked != true) { SetBeaconing(false); BeaconStatus.Text = "Beaconing off"; return; }

        if (!HasPositionSource()) { BeaconToggle.IsChecked = false; return; }
        if (!int.TryParse(AppSettings.Get("BEACON_MINUTES"), out var mins) || mins <= 0)
        {
            BeaconToggle.IsChecked = false;
            BeaconStatus.Text = "Set BEACON_MINUTES to 1 or more in Settings";
            return;
        }
        if (string.IsNullOrWhiteSpace(MyCallBox.Text))
        {
            BeaconToggle.IsChecked = false;
            BeaconStatus.Text = "Enter your call first";
            return;
        }
        if (AppSettings.Get("CONFIRM_TX") != "OFF")
        {
            var call = MyCallBox.Text!.Trim().ToUpperInvariant();
            var yes = await Confirm("Start location beaconing?",
                $"This transmits your position over the air as {call} every {mins} minute(s) via {AppSettings.Get("BEACON_PATH")}.");
            if (!yes) { BeaconToggle.IsChecked = false; BeaconStatus.Text = "Beaconing not started"; return; }
        }
        SetBeaconing(true);
        _nextBeacon = DateTime.UtcNow;
    }

    private void SetBeaconing(bool on)
    {
        BeaconToggle.Content = on ? "Beaconing: ON" : "Beaconing: OFF";
        if (!on) _nextBeacon = DateTime.MaxValue;
    }

    private void UpdateGpsIndicator()
    {
        var src = AppSettings.Get("GPS_SOURCE");
        IBrush color; string text;
        if (src == "Fixed") { color = Brushes.LightGreen; text = "GPS: fixed position"; }
        else if (src != "Serial GPS") { color = Brushes.Gray; text = "GPS: off (choose a source in Settings)"; }
        else if (!_gps.IsRunning) { color = Brushes.Gray; text = _gps.Status.StartsWith("Cannot") ? "GPS: " + _gps.Status : "GPS: not connected (click Connect GPS)"; }
        else if (!_gps.ReceivingData) { color = Brushes.Orange; text = $"GPS: no data from {AppSettings.Get("GPS_PORT")} (check baud)"; }
        else if (_gps.FreshFix is { } f)
        {
            color = Brushes.LimeGreen;
            text = $"GPS: FIX ({f.Satellites} sats)  {f.Lat.ToString("0.0000", CultureInfo.InvariantCulture)}, {f.Lon.ToString("0.0000", CultureInfo.InvariantCulture)}";
        }
        else { color = Brushes.Gold; text = "GPS: connected, searching for fix..."; }
        GpsConnectBtn.Content = _gps.IsRunning ? "Disconnect GPS" : "Connect GPS";
        GpsIndicator.Text = text;
        GpsIndicator.Foreground = color;
    }

    private void BeaconTick()
    {
        UpdateGpsIndicator();
        if (BeaconToggle.IsChecked != true || DateTime.UtcNow < _nextBeacon) return;

        if (!_link.IsOpen || !_link.KissMode) { BeaconStatus.Text = "Waiting: connect and turn KISS on to transmit"; return; }
        if (!TryGetPosition(out var lat, out var lon, out var why)) { BeaconStatus.Text = "Waiting: " + why; return; }

        var call = MyCallBox.Text?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(call)) { BeaconStatus.Text = "Waiting: enter your call"; return; }

        var path = AppSettings.Get("BEACON_PATH").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var info = GpsService.FormatAprsPosition(lat, lon, AppSettings.Get("SYMBOL"), AppSettings.Get("BEACON_COMMENT"));
        _link.SendBytes(Kiss.Wrap(Kiss.BuildUiFrame(call, "APRS", path, info)));
        Append($"» BEACON {call}>APRS{(path.Length > 0 ? "," + string.Join(",", path) : "")}:{info}\n", Brushes.Cyan, true);
        TrackBeacon(info);

        int.TryParse(AppSettings.Get("BEACON_MINUTES"), out var mins);
        _nextBeacon = DateTime.UtcNow.AddMinutes(Math.Max(1, mins));
        BeaconStatus.Text = $"Last beacon {DateTime.Now:HH:mm:ss}, next in {Math.Max(1, mins)} min";
    }

    private bool TryGetPosition(out double lat, out double lon, out string why)
    {
        lat = lon = 0;
        why = "";
        if (AppSettings.Get("GPS_SOURCE") == "Serial GPS")
        {
            if (_gps.FreshFix is { } f) { lat = f.Lat; lon = f.Lon; return true; }
            why = "no GPS fix yet (" + _gps.Status + ")";
            return false;
        }
        if (double.TryParse(AppSettings.Get("LATITUDE"), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
            double.TryParse(AppSettings.Get("LONGITUDE"), NumberStyles.Float, CultureInfo.InvariantCulture, out lon) &&
            Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)
            return true;
        why = "set a valid fixed latitude and longitude in Settings";
        return false;
    }

    private async Task<bool> Confirm(string title, string text)
    {
        var yes = new Button { Content = "Start", IsDefault = true };
        var no = new Button { Content = "Cancel", IsCancel = true };
        var win = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
                },
            },
        };
        yes.Click += (_, _) => win.Close(true);
        no.Click += (_, _) => win.Close(false);
        return await win.ShowDialog<bool>(this);
    }
}


