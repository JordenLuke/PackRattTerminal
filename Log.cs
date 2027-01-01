using System;
using System.IO;
using System.Text;

namespace PackRattTerminal;

/// <summary>Timestamped diagnostics to the console, a log file, and an optional UI sink.</summary>
public static class Log
{
    private static readonly object Gate = new();
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PackRattTerminal", "logs", $"session-{DateTime.Now:yyyyMMdd-HHmmss}.log");

    private const long MaxBytes = 3L * 1024 * 1024;
    private const long KeepBytes = 2L * 1024 * 1024;
    private static long _size;

    public static event Action<string>? Line;

    // Keep the newest ~2 MB so the session log never grows past the 3 MB cap.
    private static void Trim()
    {
        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            int start = (int)Math.Max(0, bytes.Length - KeepBytes);
            while (start < bytes.Length && bytes[start - 1 < 0 ? 0 : start - 1] != (byte)'\n' && start > 0) start++;
            var note = Encoding.UTF8.GetBytes("[older log lines trimmed to stay under 3 MB]" + Environment.NewLine);
            using var fs = new FileStream(FilePath, FileMode.Create, FileAccess.Write);
            fs.Write(note);
            fs.Write(bytes, start, bytes.Length - start);
            _size = note.Length + bytes.Length - start;
        }
        catch { }
    }

    public static void Info(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {msg}";
        lock (Gate)
        {
            Console.WriteLine(line);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var text = line + Environment.NewLine;
                File.AppendAllText(FilePath, text);
                _size += Encoding.UTF8.GetByteCount(text);
                if (_size > MaxBytes) Trim();
            }
            catch { }
        }
        Line?.Invoke(line);
    }

    public static string Hex(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length * 3);
        foreach (var b in data) sb.Append(b.ToString("X2")).Append(' ');
        return sb.ToString().TrimEnd();
    }

    public static string Printable(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length);
        foreach (var b in data)
        {
            int c = b & 0x7F;
            sb.Append(c is >= 32 and <= 126 ? (char)c : '.');
        }
        return sb.ToString();
    }
}
