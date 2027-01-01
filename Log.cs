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

    public static event Action<string>? Line;

    public static void Info(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {msg}";
        lock (Gate)
        {
            Console.WriteLine(line);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, line + Environment.NewLine);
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
