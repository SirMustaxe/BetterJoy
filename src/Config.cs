using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace BetterJoyForCemu;

public static class Config
{
    private static readonly string _path;
    private static readonly Dictionary<string, string> _variables = new();
    private static readonly string[] _orderedKeys =
    {
        "ProgressiveScan", "StartInTray", "capture", "home",
        "sl_l", "sl_r", "sr_l", "sr_r",
        "shake", "reset_mouse", "active_gyro"
    };

    static Config()
    {
        _path = Path.Combine(AppContext.BaseDirectory, "settings");
    }

    public static string GetDefaultValue(string key) => key switch
    {
        "ProgressiveScan" => "1",
        "capture" => "key_44",
        "reset_mouse" => "joy_10",
        _ => "0"
    };

    public static void Init(List<KeyValuePair<string, float[]>> caliData)
    {
        foreach (string key in _orderedKeys)
        {
            _variables[key] = GetDefaultValue(key);
        }

        if (File.Exists(_path))
        {
            string[] lines = File.ReadAllLines(_path);
            if (lines.Length < _orderedKeys.Length)
            {
                WriteAll(caliData);
                return;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i]?.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                string[] tokens = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                try
                {
                    if (i < _orderedKeys.Length && tokens.Length >= 2)
                    {
                        _variables[tokens[0]] = tokens[1];
                    }
                    else if (i >= _orderedKeys.Length)
                    {
                        caliData.Clear();
                        foreach (string entry in tokens)
                        {
                            string[] parts = entry.Split(',');
                            if (parts.Length < 2) continue;
                            float[] vals = new float[6];
                            for (int k = 1; k < parts.Length && k <= 6; k++)
                            {
                                vals[k - 1] = float.Parse(parts[k], CultureInfo.InvariantCulture);
                            }
                            caliData.Add(new KeyValuePair<string, float[]>(parts[0], vals));
                        }
                        if (caliData.Count == 0)
                        {
                            caliData.Add(new KeyValuePair<string, float[]>("0", new float[] { 0f, 0f, 0f, -710f, 0f, 0f }));
                        }
                    }
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or IndexOutOfRangeException)
                {
                    AppLog.Warn("Config", Loc.Pick($"Linha {i + 1} do ficheiro 'settings' é inválida e foi ignorada", $"Line {i + 1} of the 'settings' file is invalid and was ignored"), ex);
                }
            }
            return;
        }

        WriteAll(caliData);
    }

    private static void WriteAll(List<KeyValuePair<string, float[]>> caliData)
    {
        var lines = new List<string>();
        foreach (string key in _orderedKeys)
        {
            lines.Add($"{key} {_variables[key]}");
        }
        lines.Add(SerializeCaliData(caliData));
        File.WriteAllLines(_path, lines);
    }

    private static string SerializeCaliData(List<KeyValuePair<string, float[]>> caliData)
    {
        var items = new List<string>();
        foreach (var kv in caliData)
        {
            string[] vals = new string[kv.Value.Length];
            for (int i = 0; i < kv.Value.Length; i++)
            {
                vals[i] = kv.Value[i].ToString(CultureInfo.InvariantCulture);
            }
            items.Add(kv.Key + "," + string.Join(",", vals));
        }
        return string.Join(" ", items);
    }

    public static int IntValue(string key)
    {
        if (!_variables.TryGetValue(key, out string val)) return 0;
        return int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int res) ? res : 0;
    }

    public static string Value(string key) => _variables.TryGetValue(key, out string val) ? val : "";

    public static bool SetValue(string key, string value)
    {
        if (!_variables.ContainsKey(key)) return false;
        _variables[key] = value;
        return true;
    }

    public static void SaveCaliData(List<KeyValuePair<string, float[]>> caliData)
    {
        try
        {
            string[] existing = File.Exists(_path) ? File.ReadAllLines(_path) : Array.Empty<string>();
            if (existing.Length <= _orderedKeys.Length)
            {
                WriteAll(caliData);
                return;
            }
            existing[_orderedKeys.Length] = SerializeCaliData(caliData);
            File.WriteAllLines(_path, existing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Config", Loc.Pick("Não foi possível guardar a calibração no ficheiro 'settings'", "Could not save the calibration to the 'settings' file"), ex);
        }
    }

    public static void Save()
    {
        try
        {
            string[] existing = File.Exists(_path) ? File.ReadAllLines(_path) : Array.Empty<string>();
            if (existing.Length < _orderedKeys.Length)
            {
                var lines = new List<string>();
                foreach (string key in _orderedKeys)
                {
                    lines.Add($"{key} {_variables[key]}");
                }
                if (existing.Length > _orderedKeys.Length)
                {
                    lines.Add(existing[_orderedKeys.Length]);
                }
                File.WriteAllLines(_path, lines);
                return;
            }

            for (int i = 0; i < _orderedKeys.Length; i++)
            {
                string k = _orderedKeys[i];
                existing[i] = $"{k} {_variables[k]}";
            }
            File.WriteAllLines(_path, existing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Config", Loc.Pick("Não foi possível guardar o ficheiro 'settings'", "Could not save the 'settings' file"), ex);
        }
    }
}
