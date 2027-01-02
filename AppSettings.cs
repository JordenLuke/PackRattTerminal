using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PakRattTerminal;

/// <summary>Settings that belong to this app only (never sent to the TNC), stored as JSON.</summary>
public static class AppSettings
{
    /// <summary>App data folder. A folder from before the PAKRATT rename is moved over once so settings and logs are kept.</summary>
    public static readonly string DataDir = ResolveDataDir();

    private static string ResolveDataDir()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(root, "PakRattTerminal");
        var old = Path.Combine(root, "PackRattTerminal");
        try { if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir); } catch { }
        return dir;
    }

    private static readonly string FilePath = Path.Combine(DataDir, "settings.json");

    public static readonly Dictionary<string, string> Defaults = new()
    {
        ["GPS_SOURCE"] = "Off",
        ["GPS_PORT"] = "",
        ["GPS_BAUD"] = "4800",
        ["GPS_AUTOCONNECT"] = "OFF",
        ["TNC_AUTOCONNECT"] = "OFF",
        ["TNC_PORT"] = "",
        ["TNC_BAUD"] = "1200",
        ["TNC_FORMAT"] = "8N1",
        ["LATITUDE"] = "",
        ["LONGITUDE"] = "",
        ["BEACON_MINUTES"] = "0",
        ["BEACON_PATH"] = "WIDE1-1",
        ["SYMBOL"] = "/>",
        ["BEACON_COMMENT"] = "",
        ["CONFIRM_TX"] = "ON",
    };

    private static Dictionary<string, string> _values = Load();

    private static Dictionary<string, string> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) { Log.Info("AppSettings load failed: " + ex.Message); }
        return new();
    }

    public static event Action? Changed;
    public static event Action<double>? ScaleChanged;
    public static void NotifyScale(double s) => ScaleChanged?.Invoke(s);
    public static void NotifyChanged() => Changed?.Invoke();

    public static string Get(string key) =>
        _values.TryGetValue(key, out var v) ? v : Defaults.GetValueOrDefault(key, "");

    public static void Set(string key, string value)
    {
        _values[key] = value;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_values, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Info("AppSettings save failed: " + ex.Message); }
    }
}
