using System;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace PackRattTerminal;

/// <summary>
/// Thin serial wrapper for an AEA PK-232 / PacRat 232 in terminal (non-KISS) mode.
/// </summary>
public sealed class PacRatLink : IDisposable
{
    private SerialPort? _port;
    private Thread? _reader;
    private volatile bool _running;

    public event Action<string>? TextReceived;
    public event Action<string>? Error;
    public event Action<byte[]>? FrameReceived;

    private readonly Kiss.Decoder _decoder = new();
    private readonly object _textGate = new();
    private readonly StringBuilder _recent = new();
    private readonly StringBuilder _capture = new();
    private volatile bool _silent;

    /// <summary>Suppresses TextReceived (used while a command's reply is being captured).</summary>
    public bool Silent { get => _silent; set => _silent = value; }

    /// <summary>Sends a command line and returns the TNC's reply text up to the next "cmd:" prompt.</summary>
    public string Transact(string command, int timeoutMs = 3000)
    {
        lock (_textGate) _capture.Clear();
        Silent = true;
        try
        {
            SendLine(command);
            var end = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < end)
            {
                lock (_textGate) if (_capture.ToString().Contains("cmd:")) break;
                Thread.Sleep(30);
            }
            lock (_textGate) return _capture.ToString();
        }
        finally { Silent = false; }
    }
    private bool _kissMode;

    public bool KissMode
    {
        get => _kissMode;
        set { if (_kissMode != value) Log.Info("KISS mode -> " + (value ? "ON" : "OFF")); _kissMode = value; }
    }

    /// <summary>Waits until a prompt (e.g. "cmd:") appears in received text after this call.</summary>
    public bool WaitFor(string token, int timeoutMs)
    {
        lock (_textGate) _recent.Clear();
        var end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            lock (_textGate) if (_recent.ToString().Contains(token)) return true;
            Thread.Sleep(50);
        }
        Log.Info($"WAIT for '{token}' timed out after {timeoutMs} ms");
        return false;
    }

    public event Action? KissDetected;
    private int _prevByte = -1;

    private bool HasKissDataStart(ReadOnlySpan<byte> b)
    {
        bool found = false;
        foreach (var x in b)
        {
            if (_prevByte == 0xC0 && x == 0x00) found = true;
            _prevByte = x;
        }
        return found;
    }

    /// <summary>True once any byte has been received since the port was opened.</summary>
    public volatile bool AnyRx;

    private long _lastRxTick;

    /// <summary>Waits until nothing has been received for quietMs (or maxMs passes). Returns true if the line went quiet.</summary>
    public bool WaitForQuiet(int quietMs, int maxMs)
    {
        var end = Environment.TickCount64 + maxMs;
        while (Environment.TickCount64 < end)
        {
            if (Environment.TickCount64 - Interlocked.Read(ref _lastRxTick) >= quietMs) return true;
            Thread.Sleep(50);
        }
        return false;
    }

    public bool IsOpen => _port?.IsOpen == true;

    public static string[] PortNames() => SerialPort.GetPortNames();

    public void Open(string portName, int baud, int dataBits, Parity parity)
    {
        Close();
        _port = new SerialPort(portName, baud, parity, dataBits, StopBits.One)
        {
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 200,
            WriteTimeout = 2000,
        };
        _port.Open();
        AnyRx = false;
        Log.Info($"OPEN {portName} {baud} {dataBits}{(parity == Parity.Even ? 'E' : 'N')}1 DTR/RTS on");
        _running = true;
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "PacRatReader" };
        _reader.Start();
    }

    public void Close()
    {
        if (KissMode && _port is { IsOpen: true })
        {
            SendBytes(Kiss.ExitFrame);
            Thread.Sleep(300);
            KissMode = false;
        }
        _running = false;
        _reader?.Join(500);
        _reader = null;
        if (_port != null) Log.Info("CLOSE port");
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _port = null;
    }

    /// <summary>Sends text followed by a carriage return.</summary>
    public void SendLine(string text) => SendRaw(text + "\r");

    public void SendRaw(string text)
    {
        if (_port is not { IsOpen: true }) return;
        var bytes = Encoding.Latin1.GetBytes(text);
        Log.Info($"TX {bytes.Length}B hex: {Log.Hex(bytes)} | txt: {Log.Printable(bytes)}");
        try { _port.Write(bytes, 0, bytes.Length); }
        catch (Exception ex) { Log.Info("TX ERROR " + ex.Message); Error?.Invoke(ex.Message); }
    }

    public void SendBytes(params byte[] data)
    {
        if (_port is not { IsOpen: true }) return;
        Log.Info($"TX {data.Length}B hex: {Log.Hex(data)}");
        try { _port.Write(data, 0, data.Length); }
        catch (Exception ex) { Log.Info("TX ERROR " + ex.Message); Error?.Invoke(ex.Message); }
    }

    public void SendControl(byte code) => SendRaw(((char)code).ToString());

    /// <summary>Sends a control byte and waits for a token in the reply (buffer cleared first, so the reply can't be missed).</summary>
    public bool SendControlAndWait(byte code, string token, int timeoutMs)
    {
        lock (_textGate) _recent.Clear();
        SendControl(code);
        var end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            lock (_textGate) if (_recent.ToString().Contains(token)) return true;
            Thread.Sleep(30);
        }
        return false;
    }

    /// <summary>Sends a serial BREAK (which the PK-232 honours even while transmitting) and waits for a token.</summary>
    public bool SendBreakAndWait(string token, int timeoutMs)
    {
        if (_port is not { IsOpen: true }) return false;
        lock (_textGate) _recent.Clear();
        Log.Info("TX BREAK");
        try
        {
            _port.BreakState = true;
            Thread.Sleep(400);
            _port.BreakState = false;
        }
        catch (Exception ex) { Log.Info("BREAK ERROR " + ex.Message); Error?.Invoke(ex.Message); return false; }
        var end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            lock (_textGate) if (_recent.ToString().Contains(token)) return true;
            Thread.Sleep(30);
        }
        return false;
    }

    private void ReadLoop()
    {
        var buf = new byte[512];
        while (_running)
        {
            try
            {
                int n = _port!.Read(buf, 0, buf.Length);
                if (n <= 0) continue;
                Log.Info($"RX {n}B ({(KissMode ? "KISS" : "TEXT")}) hex: {Log.Hex(buf.AsSpan(0, n))} | txt: {Log.Printable(buf.AsSpan(0, n))}");
                AnyRx = true;
                _lastRxTick = Environment.TickCount64;(buf.AsSpan(0, n)))
                if (!KissMode && HasKissDataStart(buf.AsSpan(0, n)))(buf.AsSpan(0, n)))                {
                    KissMode = true;
                    KissDetected?.Invoke();
                }
                if (KissMode)
                {
                    int frames = 0;
                    foreach (var f in _decoder.Feed(buf.AsSpan(0, n)))
                    {
                        frames++;
                        Log.Info($"KISS frame {f.Length}B -> {Kiss.FormatFrame(f)}");
                        FrameReceived?.Invoke(f);
                    }
                    if (frames == 0) Log.Info("KISS: bytes received but no complete frame yet");
                    continue;
                }
                lock (_textGate)
                {
                    _recent.Append(Log.Printable(buf.AsSpan(0, n)));
                    if (_recent.Length > 4000) _recent.Remove(0, _recent.Length - 2000);
                }
                var sb = new StringBuilder(n);
                for (int i = 0; i < n; i++)
                {
                    // Factory units run 7E1; strip the parity bit.
                    byte c = (byte)(buf[i] & 0x7F);
                    if (c == '\r') sb.Append('\n');
                    else if (c == '\n') continue;
                    else if (c == '\b') sb.Append('\b');
                    else if (c >= 32 || c == '\t') sb.Append((char)c);
                }
                if (sb.Length > 0)
                {
                    lock (_textGate) _capture.Append(sb);
                    if (!Silent) TextReceived?.Invoke(sb.ToString());
                }
            }
            catch (TimeoutException) { }
            catch (Exception ex)
            {
                Log.Info("READ ERROR " + ex.Message);
                if (_running) Error?.Invoke(ex.Message);
                break;
            }
        }
    }

    public void Dispose() => Close();
}
