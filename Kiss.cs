using System;
using System.Collections.Generic;
using System.Text;

namespace PackRattTerminal;

/// <summary>KISS framing plus minimal AX.25 UI-frame encode/decode for APRS.</summary>
public static class Kiss
{
    private const byte Fend = 0xC0, Fesc = 0xDB, Tfend = 0xDC, Tfesc = 0xDD;

    public static readonly byte[] ExitFrame = { Fend, 0xFF, Fend };

    public static byte[] Wrap(byte[] ax25)
    {
        var o = new List<byte> { Fend, 0x00 };
        foreach (var b in ax25)
        {
            if (b == Fend) { o.Add(Fesc); o.Add(Tfend); }
            else if (b == Fesc) { o.Add(Fesc); o.Add(Tfesc); }
            else o.Add(b);
        }
        o.Add(Fend);
        return o.ToArray();
    }

    /// <summary>Incremental KISS de-framer; returns complete data frames (command byte removed).</summary>
    public sealed class Decoder
    {
        private readonly List<byte> _buf = new();
        private bool _esc;
        private bool _inFrame;

        public IEnumerable<byte[]> Feed(ReadOnlySpan<byte> data)
        {
            var result = new List<byte[]>();
            foreach (var b in data)
            {
                if (b == Fend)
                {
                    if (_inFrame && _buf.Count > 1 && (_buf[0] & 0x0F) == 0)
                        result.Add(_buf.GetRange(1, _buf.Count - 1).ToArray());
                    _buf.Clear(); _esc = false; _inFrame = true;
                    continue;
                }
                if (!_inFrame) continue;
                if (_esc)
                {
                    _buf.Add(b == Tfend ? Fend : b == Tfesc ? Fesc : b);
                    _esc = false;
                }
                else if (b == Fesc) _esc = true;
                else _buf.Add(b);
            }
            return result;
        }
    }

    public static string FormatFrame(byte[] f)
    {
        if (f.Length < 16) return $"[short frame {f.Length} bytes]";
        var addrs = new List<string>();
        int i = 0;
        while (i + 7 <= f.Length)
        {
            var sb = new StringBuilder();
            for (int k = 0; k < 6; k++)
            {
                char c = (char)(f[i + k] >> 1);
                if (c != ' ') sb.Append(c);
            }
            int ssid = (f[i + 6] >> 1) & 0x0F;
            if (ssid != 0) sb.Append('-').Append(ssid);
            bool repeated = i >= 14 && (f[i + 6] & 0x80) != 0;
            addrs.Add(sb + (repeated ? "*" : ""));
            bool last = (f[i + 6] & 0x01) != 0;
            i += 7;
            if (last) break;
        }
        if (addrs.Count < 2) return "[bad frame]";
        i += 2; // control + PID
        string info = i <= f.Length
            ? Encoding.Latin1.GetString(f, i, f.Length - i).TrimEnd('\r', '\n')
            : "";
        var via = addrs.Count > 2 ? "," + string.Join(",", addrs.GetRange(2, addrs.Count - 2)) : "";
        return $"{addrs[1]}>{addrs[0]}{via}:{info}";
    }

    public static byte[] BuildUiFrame(string source, string dest, string[] path, string info)
    {
        var o = new List<byte>();
        var calls = new List<string> { dest, source };
        calls.AddRange(path);
        for (int n = 0; n < calls.Count; n++)
        {
            var addr = EncodeAddress(calls[n], n == calls.Count - 1);
            if (n == 0) addr[6] |= 0x80; // command bit on the destination, as HamRadioGames does
            o.AddRange(addr);
        }
        o.Add(0x03);
        o.Add(0xF0);
        o.AddRange(Encoding.Latin1.GetBytes(info));
        return o.ToArray();
    }

    private static byte[] EncodeAddress(string call, bool last)
    {
        var parts = call.ToUpperInvariant().Split('-');
        var name = parts[0].PadRight(6).Substring(0, 6);
        int ssid = parts.Length > 1 && int.TryParse(parts[1], out var s) ? s & 0x0F : 0;
        var r = new byte[7];
        for (int i = 0; i < 6; i++) r[i] = (byte)(name[i] << 1);
        r[6] = (byte)(0x60 | (ssid << 1) | (last ? 1 : 0));
        return r;
    }
}
