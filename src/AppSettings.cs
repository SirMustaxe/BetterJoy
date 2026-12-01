using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BetterJoyForCemu;

/// <summary>
/// Thread-safe configuration manager mapped directly to BetterJoyForCemu.exe.config
/// so existing user settings are preserved across .NET 8 builds.
/// </summary>
public static class AppSettings
{
    private static readonly object _sync = new();
    private static readonly string _configPath;

    private static readonly (string Key, string DefaultValue)[] _knownDefaults =
    {
        ("IP", "127.0.0.1"),
        ("Port", "26760"),
        ("MotionServer", "true"),
        ("LowFreqRumble", "40"),
        ("HighFreqRumble", "120"),
        ("EnableRumble", "true"),
        ("EnableShakeInput", "false"),
        ("ShakeInputSensitivity", "10"),
        ("ShakeInputDelay", "200"),
        ("SwapAB", "false"),
        ("SwapXY", "false"),
        ("AllowCalibration", "false"),
        ("acc_sensiti", "16384,16384,16384"),
        ("gyr_sensiti", "18642,18642,18642"),
        ("stick_cal", "0x780,0x780,0x780,0x830,0x780,0x780"),
        ("deadzone", "200"),
        ("stick2_cal", "0x780,0x780,0x780,0x830,0x780,0x780"),
        ("deadzone2", "200"),
        ("GyroAnalogSliders", "false"),
        ("GyroAnalogSensitivity", "400"),
        ("PurgeAffectedDevices", "false"),
        ("PurgeWhitelist", "false"),
        ("UseHIDG", "false"),
        ("UseHidHide", "true"),
        ("HomeLEDOn", "true"),
        ("UseIncrementalLights", "true"),
        ("GyroToJoyOrMouse", "false"),
        ("UseFilteredIMU", "true"),
        ("AHRS_beta", "0.05"),
        ("GyroMouseSensitivityX", "1200"),
        ("GyroMouseSensitivityY", "800"),
        ("GyroStickSensitivityX", "40.0"),
        ("GyroStickSensitivityY", "10.0"),
        ("GyroStickReduction", "1.5"),
        ("GyroHoldToggle", "true"),
        ("GyroMouseLeftHanded", "false"),
        ("DragToggle", "false"),
        ("ShowAsXInput", "true"),
        ("ShowAsDS4", "false"),
        ("AutoPowerOff", "false"),
        ("PowerOffInactivity", "-1"),
        ("HomeLongPowerOff", "true"),
        ("ChangeOrientationDoubleClick", "true"),
        ("DoNotRejoinJoycons", "false"),
        ("AutoSwitchBluetoothMode", "true"),
        ("BluetoothKeepAliveMs", "1500"),
        ("BluetoothDropTimeoutMs", "6000"),
        ("Language", "auto"),
        ("ActiveProfile", "xbox_360"),
        ("ProfileSwitchCombo", "true"),
        ("AutoProfiles", "true"),
        ("AutoHideWithHidHide", "false"),
        ("NotifyBattery", "true"),
        ("NotifyConnection", "true"),
        ("NotifyConflicts", "true"),
        ("NotifyProfile", "false"),
        ("DetectSyncMode", "true"),
        ("PlayStationSupport", "true"),
        ("PlayStationVirtualXbox", "false"),
        ("XboxBatteryMonitor", "true"),
        ("CheckForUpdates", "true"),
        ("CloseButtonAction", "ask"),
        ("ConfirmPowerOff", "true"),
        ("NotifyUpdates", "true"),
        ("UpdateRepository", "SirMustaxe/BetterJoy"),
        ("DebugType", "0")
    };

    private static readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);

    static AppSettings()
    {
        string baseDir = AppContext.BaseDirectory;
        string primary = Path.Combine(baseDir, "BetterJoyForCemu.exe.config");
        string fallback = Path.Combine(baseDir, "BetterJoyForCemu.dll.config");
        _configPath = File.Exists(primary) ? primary : (File.Exists(fallback) ? fallback : primary);
        Reload();
    }

    public static string ConfigFilePath => _configPath;

    public static void Reload()
    {
        lock (_sync)
        {
            _cache.Clear();
            foreach (var (key, def) in _knownDefaults)
            {
                _cache[key] = def;
            }

            if (!File.Exists(_configPath))
            {
                return;
            }

            try
            {
                var map = new ExeConfigurationFileMap { ExeConfigFilename = _configPath };
                Configuration cfg = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);
                foreach (KeyValueConfigurationElement item in cfg.AppSettings.Settings)
                {
                    if (!string.IsNullOrEmpty(item.Key))
                    {
                        _cache[item.Key] = item.Value ?? string.Empty;
                    }
                }
            }
            catch (ConfigurationErrorsException ex)
            {
                // Logged to file only: the UI is not up yet while settings load at startup.
                AppLog.Warn("AppSettings", $"'{Path.GetFileName(_configPath)}' está corrompido; a usar valores por defeito", ex, toUi: false);
            }
        }
    }

    public static string GetString(string key, string fallback = "")
    {
        lock (_sync)
        {
            if (_cache.TryGetValue(key, out string val) && val != null)
            {
                return val;
            }
            return fallback;
        }
    }

    public static bool GetBool(string key, bool fallback = false)
    {
        string val = GetString(key);
        return bool.TryParse(val, out bool result) ? result : fallback;
    }

    public static int GetInt(string key, int fallback = 0)
    {
        string val = GetString(key);
        return int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : fallback;
    }

    public static ushort GetUShort(string key, ushort fallback = 0)
    {
        string val = GetString(key);
        return ushort.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort result) ? result : fallback;
    }

    public static float GetFloat(string key, float fallback = 0f)
    {
        string val = GetString(key);
        if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float result))
        {
            return result;
        }
        return float.TryParse(val?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out result) ? result : fallback;
    }

    public static IReadOnlyList<KeyValuePair<string, string>> GetAllEditableEntries()
    {
        lock (_sync)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<KeyValuePair<string, string>>();
            foreach (var (key, _) in _knownDefaults)
            {
                if (seen.Add(key))
                {
                    list.Add(new KeyValuePair<string, string>(key, _cache.TryGetValue(key, out var v) ? v : ""));
                }
            }
            foreach (var kv in _cache)
            {
                if (seen.Add(kv.Key))
                {
                    list.Add(kv);
                }
            }
            return list;
        }
    }

    public static bool SaveBatch(IEnumerable<KeyValuePair<string, string>> updates)
    {
        lock (_sync)
        {
            try
            {
                Configuration cfg;
                if (File.Exists(_configPath))
                {
                    var map = new ExeConfigurationFileMap { ExeConfigFilename = _configPath };
                    cfg = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);
                }
                else
                {
                    var map = new ExeConfigurationFileMap { ExeConfigFilename = _configPath };
                    cfg = ConfigurationManager.OpenMappedExeConfiguration(map, ConfigurationUserLevel.None);
                }

                var settings = cfg.AppSettings.Settings;
                foreach (var kv in updates)
                {
                    string cleanVal = kv.Value ?? string.Empty;
                    _cache[kv.Key] = cleanVal;
                    if (settings[kv.Key] != null)
                    {
                        settings[kv.Key].Value = cleanVal;
                    }
                    else
                    {
                        settings.Add(kv.Key, cleanVal);
                    }
                }

                cfg.Save(ConfigurationSaveMode.Modified);
                return true;
            }
            catch (Exception ex) when (ex is ConfigurationErrorsException or IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("AppSettings", Loc.Pick("Não foi possível guardar as definições", "Could not save the settings"), ex);
                return false;
            }
        }
    }

    public static bool SetAndSave(string key, string value)
    {
        return SaveBatch(new[] { new KeyValuePair<string, string>(key, value) });
    }
}
