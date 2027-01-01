using System;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace PackRattTerminal;

public readonly record struct GpsFix(double Lat, double Lon, DateTime TimeUtc, int Satellites);

/// <summary>Reads NMEA sentences from a serial GPS module and keeps the latest valid fix.</summary>
public sealed class GpsService : IDisposable
{
    private SerialPort? _port;
    private Thread? _thread;
    private volatile bool _stop;
    private readonly object _lock = new();
    private GpsFix? _fix;

    /// <summary>Raised for every raw NMEA line received (any thread).</summary>
    public event Action<string>? LineReceived;

    public string Status { get; private set; } = "GPS off";
    public bool IsRunning => _port != null;

    public GpsFix? Fix
    {
        get { lock (_lock) return _fix; }
    }

    /// <summary>The fix is considered stale if no valid sentence arrived for this long.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);
    private DateTime _lastFixAt = DateTime.MinValue;
    private DateTime _lastDataAt = DateTime.MinValue;

    /// <summary>True while valid NMEA sentences are arriving (the module is connected and talking).</summary>
    public bool ReceivingData => IsRunning && DateTime.UtcNow - _lastDataAt < TimeSpan.FromSeconds(5);

    public GpsFix? FreshFix
    {
        get { lock (_lock) return _fix != null && DateTime.UtcNow - _lastFixAt < MaxAge ? _fix : null; }
    }

    public void Start(string portName, int baud)
    {
        Stop();
        if (string.IsNullOrWhiteSpace(portName)) { Status = "Choose a GPS COM port"; return; }
        try
        {
            _port = new SerialPort(portName, baud, Parity.None, 8, StopBits.One) { ReadTimeout = 500, NewLine = "\n" };
            _port.Open();
        }
        catch (Exception ex)
        {
            _port?.Dispose();
            _port = null;
            Status = $"Cannot open {portName}: {ex.Message}";
            Log.Info("GPS " + Status);
            return;
        }
        _lastDataAt = DateTime.MinValue;
        Status = $"Waiting for fix on {portName}...";
        Log.Info($"GPS opened {portName} {baud}");
        _stop = false;
        _thread = new Thread(ReadLoop) { IsBackground = true, Name = "GPS" };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        try { _thread?.Join(1500); } catch { }
        try { _port?.Dispose(); } catch { }
        _thread = null;
        _port = null;
        lock (_lock) _fix = null;
        Status = "GPS off";
    }

    private void ReadLoop()
    {
        var sb = new StringBuilder();
        var port = _port;
        while (!_stop && port != null)
        {
            try
            {
                int b = port.ReadByte();
                if (b < 0) continue;
                if (b == '\n' || b == '\r')
                {
                    if (sb.Length > 0) Handle(sb.ToString());
                    sb.Clear();
                }
                else if (sb.Length < 200) sb.Append((char)b);
            }
            catch (TimeoutException) { }
            catch (Exception ex)
            {
                if (!_stop) { Status = "GPS read error: " + ex.Message; Log.Info(Status); }
                return;
            }
        }
    }

    private void Handle(string line)
    {
        LineReceived?.Invoke(line);
        if (line.Length < 10 || line[0] != '$' || !ChecksumOk(line)) return;
        _lastDataAt = DateTime.UtcNow;
        var body = line.Substring(1, line.IndexOf('*') - 1).Split(',');
        string type = body[0].Length >= 5 ? body[0].Substring(2) : body[0];
        if (type == "RMC" && body.Length > 6)
        {
            if (body[2] != "A")
            {
                if (_fix == null) Status = "No fix yet (GPS is searching)";
                return;
            }
            if (TryCoord(body[3], body[4], out var lat) && TryCoord(body[5], body[6], out var lon))
                SetFix(lat, lon, _sats);
        }
        else if (type == "GGA" && body.Length > 7)
        {
            int.TryParse(body[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out _sats);
        }
    }

    private int _sats;

    private void SetFix(double lat, double lon, int sats)
    {
        lock (_lock)
        {
            _fix = new GpsFix(lat, lon, DateTime.UtcNow, sats);
            _lastFixAt = DateTime.UtcNow;
        }
        Status = $"Fix, {sats} satellites";
    }

    public static readonly int[] CommonBauds = { 4800, 9600, 38400, 115200, 19200, 57600 };

    // Listens on each baud for a valid NMEA sentence; returns the first baud that produces one.
    public static async System.Threading.Tasks.Task<int?> DetectBaudAsync(string portName, int[] bauds, int listenMs = 2500)
    {
        foreach (var baud in bauds)
        {
            var found = await System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    using var sp = new System.IO.Ports.SerialPort(portName, baud) { ReadTimeout = 300, NewLine = "\n" };
                    sp.Open();
                    var end = DateTime.UtcNow.AddMilliseconds(listenMs);
                    while (DateTime.UtcNow < end)
                    {
                        try
                        {
                            var line = sp.ReadLine().Trim();
                            if (line.Length > 10 && line[0] == '$' && ChecksumOk(line)) return true;
                        }
                        catch (TimeoutException) { }
                    }
                }
                catch (Exception ex) { Log.Info($"GPS detect {portName}@{baud}: {ex.Message}"); }
                return false;
            });
            if (found) return baud;
        }
        return null;
    }

    private static bool ChecksumOk(string line)
    {
        int star = line.IndexOf('*');
        if (star < 0 || star + 3 > line.Length) return false;
        int sum = 0;
        for (int i = 1; i < star; i++) sum ^= line[i];
        return int.TryParse(line.AsSpan(star + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var given) && given == sum;
    }

    // NMEA coordinates are ddmm.mmmm (lat) or dddmm.mmmm (lon).
    private static bool TryCoord(string value, string hemi, out double deg)
    {
        deg = 0;
        int dot = value.IndexOf('.');
        if (dot < 3 || hemi.Length == 0) return false;
        if (!int.TryParse(value.AsSpan(0, dot - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)) return false;
        if (!double.TryParse(value.AsSpan(dot - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out var m)) return false;
        deg = d + m / 60.0;
        if (hemi == "S" || hemi == "W") deg = -deg;
        return true;
    }

    public static string FormatAprsPosition(double lat, double lon, string symbol, string comment)
    {
        char table = symbol.Length > 0 ? symbol[0] : '/';
        char code = symbol.Length > 1 ? symbol[1] : '>';
        string Part(double v, int degDigits, char pos, char neg)
        {
            char h = v >= 0 ? pos : neg;
            v = Math.Abs(v);
            int d = (int)v;
            double m = (v - d) * 60.0;
            if (m >= 59.995) { d++; m = 0; }
            return d.ToString("D" + degDigits, CultureInfo.InvariantCulture) + m.ToString("00.00", CultureInfo.InvariantCulture) + h;
        }
        return "!" + Part(lat, 2, 'N', 'S') + table + Part(lon, 3, 'E', 'W') + code + comment;
    }

    public void Dispose() => Stop();
}



