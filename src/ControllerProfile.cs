using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterJoyForCemu;

public enum VirtualOutputMode
{
    Xbox360,
    DualShock4,
    MotionUdpOnly
}

public sealed class ControllerProfile
{
    public string Id { get; set; } = "xbox_360";
    public string Name { get; set; } = "Xbox 360 (PC)";
    public string Description { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public VirtualOutputMode OutputMode { get; set; } = VirtualOutputMode.Xbox360;

    public bool SwapAB { get; set; } = true;
    public bool SwapXY { get; set; } = true;
    public bool EnableRumble { get; set; } = true;
    public int LowFreqRumble { get; set; } = 40;
    public int HighFreqRumble { get; set; } = 120;

    /// <summary>"false" (off), "mouse", "joy_left", or "joy_right"</summary>
    public string GyroToJoyOrMouse { get; set; } = "false";
    public string ActiveGyroButton { get; set; } = "0";
    public bool GyroHoldToggle { get; set; } = true;
    public bool GyroAnalogSliders { get; set; } = false;

    public string CaptureMapping { get; set; } = "key_44";
    public string HomeMapping { get; set; } = "0";
    public int DeadzoneOverride { get; set; } = -1; // -1 uses controller/calibrated deadzone

    /// <summary>Process names (e.g. "Cemu.exe") that auto-activate this profile while their window is focused.</summary>
    public List<string> AutoApps { get; set; } = new();

    public override string ToString() => Name;

    /// <summary>Deep copy, so editors never mutate the shared, loaded instance.</summary>
    public ControllerProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        OutputMode = OutputMode,
        SwapAB = SwapAB,
        SwapXY = SwapXY,
        EnableRumble = EnableRumble,
        LowFreqRumble = LowFreqRumble,
        HighFreqRumble = HighFreqRumble,
        GyroToJoyOrMouse = GyroToJoyOrMouse,
        ActiveGyroButton = ActiveGyroButton,
        GyroHoldToggle = GyroHoldToggle,
        GyroAnalogSliders = GyroAnalogSliders,
        CaptureMapping = CaptureMapping,
        HomeMapping = HomeMapping,
        DeadzoneOverride = DeadzoneOverride,
        AutoApps = new List<string>(AutoApps ?? new List<string>())
    };
}

public sealed class ControllerCalibration
{
    public string ControllerId { get; set; } = "0";
    public bool HasStickLeft { get; set; }
    public ushort[] StickLeftCal { get; set; } = { 0x780, 0x780, 0x800, 0x800, 0x780, 0x780 };
    public ushort DeadzoneLeft { get; set; } = 200;

    public bool HasStickRight { get; set; }
    public ushort[] StickRightCal { get; set; } = { 0x780, 0x780, 0x800, 0x800, 0x780, 0x780 };
    public ushort DeadzoneRight { get; set; } = 200;

    public bool HasImuBias { get; set; }
    public float[] ImuBias { get; set; } = { 0f, 0f, 0f, 0f, 0f, 0f };
}

public static class ProfileManager
{
    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string _profilesDir = Path.Combine(AppContext.BaseDirectory, "profiles");
    private static readonly string _calFile = Path.Combine(AppContext.BaseDirectory, "calibration.json");
    private static readonly object _sync = new();

    private static readonly List<ControllerProfile> _profiles = new();
    private static Dictionary<string, ControllerCalibration> _calibrations = new(StringComparer.OrdinalIgnoreCase);

    public static ControllerProfile ActiveProfile { get; private set; }

    public static IReadOnlyList<ControllerProfile> GetAllProfiles()
    {
        lock (_sync) return _profiles.ToArray();
    }

    public static void Init()
    {
        lock (_sync)
        {
            Directory.CreateDirectory(_profilesDir);
            EnsureBuiltInPresets();
            ReloadProfilesUnsafe();
            LoadCalibrationsUnsafe();

            string savedId = AppSettings.GetString("ActiveProfile", "xbox_360");
            ActiveProfile = _profiles.Find(p => p.Id.Equals(savedId, StringComparison.OrdinalIgnoreCase))
                         ?? _profiles.Find(p => p.Id.Equals("xbox_360", StringComparison.OrdinalIgnoreCase))
                         ?? _profiles[0];
        }
    }

    private static void EnsureBuiltInPresets()
    {
        ControllerProfile[] builtins =
        {
            new()
            {
                Id = "xbox_360",
                Name = "Xbox 360 / Series (PC XInput)",
                Description = "Full Windows XInput compatibility with Xbox A/B/X/Y positions, rumble, Guide (Xbox Game Bar) and PrintScreen.",
                OutputMode = VirtualOutputMode.Xbox360,
                SwapAB = true,
                SwapXY = true,
                EnableRumble = true,
                LowFreqRumble = 40,
                HighFreqRumble = 120,
                GyroToJoyOrMouse = "false",
                CaptureMapping = "key_44",
                HomeMapping = "0"
            },
            new()
            {
                Id = "ps5_dualsense",
                Name = "PlayStation (PS5 DualSense / PS4)",
                Description = "Outputs as DualShock 4 (Cross/Circle/Square/Triangle, Share, Options, Touchpad on Minus, PS button, rumble & DSU motion).",
                OutputMode = VirtualOutputMode.DualShock4,
                SwapAB = true,
                SwapXY = true,
                EnableRumble = true,
                LowFreqRumble = 40,
                HighFreqRumble = 120,
                GyroToJoyOrMouse = "false",
                CaptureMapping = "0",
                HomeMapping = "0"
            },
            new()
            {
                Id = "nintendo_switch",
                Name = "Nintendo Switch (Original A/B/X/Y)",
                Description = "1:1 Nintendo button layout (XInput + CemuHook DSU Motion Server for emulators).",
                OutputMode = VirtualOutputMode.Xbox360,
                SwapAB = false,
                SwapXY = false,
                EnableRumble = true,
                LowFreqRumble = 40,
                HighFreqRumble = 120,
                GyroToJoyOrMouse = "false",
                CaptureMapping = "key_44",
                HomeMapping = "0"
            },
            new()
            {
                Id = "gyro_shooter",
                Name = "PC Gyro Aim (Shooter / Mouse)",
                Description = "Xbox layout + hold ZL (Left Trigger) to aim mouse smoothly with controller gyroscope.",
                OutputMode = VirtualOutputMode.Xbox360,
                SwapAB = true,
                SwapXY = true,
                EnableRumble = true,
                LowFreqRumble = 40,
                HighFreqRumble = 120,
                GyroToJoyOrMouse = "mouse",
                ActiveGyroButton = "joy_12",
                GyroHoldToggle = true,
                CaptureMapping = "key_44",
                HomeMapping = "0"
            }
        };

        foreach (var preset in builtins)
        {
            string file = Path.Combine(_profilesDir, preset.Id + ".json");
            if (!File.Exists(file))
            {
                File.WriteAllText(file, JsonSerializer.Serialize(preset, _jsonOpts));
            }
        }
    }

    private static void ReloadProfilesUnsafe()
    {
        _profiles.Clear();
        foreach (string file in Directory.GetFiles(_profilesDir, "*.json"))
        {
            try
            {
                var p = JsonSerializer.Deserialize<ControllerProfile>(File.ReadAllText(file), _jsonOpts);
                if (p != null && !string.IsNullOrWhiteSpace(p.Name))
                {
                    if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Path.GetFileNameWithoutExtension(file);
                    _profiles.Add(p);
                }
                else
                {
                    AppLog.Warn("Profiles", Loc.Pick($"Perfil '{Path.GetFileName(file)}' ignorado: falta o campo \"Name\"", $"Profile '{Path.GetFileName(file)}' skipped: missing \"Name\""));
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("Profiles", Loc.Pick($"Perfil '{Path.GetFileName(file)}' ignorado: JSON inválido ou ficheiro ilegível", $"Profile '{Path.GetFileName(file)}' skipped: invalid JSON or unreadable file"), ex);
            }
        }

        _profiles.Sort((a, b) =>
        {
            int Order(string id) => id switch
            {
                "xbox_360" => 0,
                "ps5_dualsense" => 1,
                "nintendo_switch" => 2,
                "gyro_shooter" => 3,
                _ => 10
            };
            int c = Order(a.Id).CompareTo(Order(b.Id));
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    public static void SelectProfile(ControllerProfile profile, bool persist = true)
    {
        if (profile == null) return;
        lock (_sync)
        {
            ActiveProfile = profile;
        }

        if (persist)
        {
            AppSettings.SaveBatch(new[]
            {
                new KeyValuePair<string, string>("ActiveProfile", profile.Id),
                new KeyValuePair<string, string>("ShowAsXInput", (profile.OutputMode == VirtualOutputMode.Xbox360).ToString().ToLowerInvariant()),
                new KeyValuePair<string, string>("ShowAsDS4", (profile.OutputMode == VirtualOutputMode.DualShock4).ToString().ToLowerInvariant()),
                new KeyValuePair<string, string>("SwapAB", profile.SwapAB.ToString().ToLowerInvariant()),
                new KeyValuePair<string, string>("SwapXY", profile.SwapXY.ToString().ToLowerInvariant()),
                new KeyValuePair<string, string>("EnableRumble", profile.EnableRumble.ToString().ToLowerInvariant()),
                new KeyValuePair<string, string>("LowFreqRumble", profile.LowFreqRumble.ToString()),
                new KeyValuePair<string, string>("HighFreqRumble", profile.HighFreqRumble.ToString()),
                new KeyValuePair<string, string>("GyroToJoyOrMouse", profile.GyroToJoyOrMouse),
                new KeyValuePair<string, string>("GyroHoldToggle", profile.GyroHoldToggle.ToString().ToLowerInvariant()),
                new KeyValuePair<string, string>("GyroAnalogSliders", profile.GyroAnalogSliders.ToString().ToLowerInvariant())
            });
            Config.SetValue("active_gyro", profile.ActiveGyroButton ?? "0");
            Config.SetValue("capture", profile.CaptureMapping ?? "key_44");
            Config.SetValue("home", profile.HomeMapping ?? "0");
            Config.Save();
        }

        Program.mgr?.ApplyProfileToAll(profile);
    }

    public static ControllerProfile SaveCustomProfile(string name, ControllerProfile template)
    {
        string safeId = string.Concat(name.ToLowerInvariant().Split(Path.GetInvalidFileNameChars())).Replace(' ', '_');
        if (string.IsNullOrWhiteSpace(safeId)) safeId = "custom_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        ControllerProfile copy = template.Clone();
        copy.Id = safeId;
        copy.Name = name.Trim();

        lock (_sync)
        {
            string file = Path.Combine(_profilesDir, copy.Id + ".json");
            File.WriteAllText(file, JsonSerializer.Serialize(copy, _jsonOpts));
            ReloadProfilesUnsafe();
            ActiveProfile = _profiles.Find(p => p.Id == copy.Id) ?? copy;
            return ActiveProfile;
        }
    }

    /// <summary>
    /// Writes an edited profile to profiles/&lt;Id&gt;.json (overwriting it), reloads the list and returns the
    /// loaded instance. Re-applies it wherever it is in use (global or per-controller).
    /// </summary>
    public static ControllerProfile SaveProfile(ControllerProfile edited)
    {
        if (edited == null || string.IsNullOrWhiteSpace(edited.Name))
        {
            throw new InvalidDataException("O perfil precisa de um nome.");
        }
        if (string.IsNullOrWhiteSpace(edited.Id) || edited.Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidDataException("Id de perfil inválido.");
        }

        ControllerProfile saved;
        bool wasActive;
        lock (_sync)
        {
            File.WriteAllText(Path.Combine(_profilesDir, edited.Id + ".json"), JsonSerializer.Serialize(edited, _jsonOpts));
            ReloadProfilesUnsafe();
            saved = _profiles.Find(p => p.Id == edited.Id) ?? edited;
            wasActive = ActiveProfile != null && ActiveProfile.Id == saved.Id;
            if (wasActive) ActiveProfile = saved;
        }

        if (wasActive) SelectProfile(saved);
        else Program.mgr?.ApplyProfileToAll(ActiveProfile);
        return saved;
    }

    public static ControllerProfile FindById(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_sync) return _profiles.Find(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    private const string PerControllerKeyPrefix = "ProfileFor_";

    /// <summary>Profile assigned to one controller (by serial/MAC), or null when it follows the global profile.</summary>
    public static ControllerProfile GetAssignedProfile(string controllerId)
    {
        if (string.IsNullOrWhiteSpace(controllerId)) return null;
        return FindById(AppSettings.GetString(PerControllerKeyPrefix + controllerId, ""));
    }

    /// <summary>Assigned profile when present, otherwise the global active profile.</summary>
    public static ControllerProfile GetProfileFor(string controllerId) =>
        GetAssignedProfile(controllerId) ?? ActiveProfile;

    /// <summary>Pins a profile to one controller; pass null to make it follow the global profile again.</summary>
    public static void AssignProfile(string controllerId, ControllerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(controllerId)) return;
        AppSettings.SetAndSave(PerControllerKeyPrefix + controllerId, profile?.Id ?? "");
    }

    /// <summary>The profile after <paramref name="current"/> in display order (wraps around).</summary>
    public static ControllerProfile NextProfile(ControllerProfile current)
    {
        lock (_sync)
        {
            if (_profiles.Count == 0) return current;
            int idx = current == null ? -1 : _profiles.FindIndex(p => p.Id == current.Id);
            return _profiles[(idx + 1) % _profiles.Count];
        }
    }

    public static ControllerProfile ImportProfile(string sourceJsonPath)
    {
        var loaded = JsonSerializer.Deserialize<ControllerProfile>(File.ReadAllText(sourceJsonPath), _jsonOpts);
        if (loaded == null || string.IsNullOrWhiteSpace(loaded.Name))
        {
            throw new InvalidDataException("Invalid profile JSON.");
        }
        if (string.IsNullOrWhiteSpace(loaded.Id))
        {
            loaded.Id = Path.GetFileNameWithoutExtension(sourceJsonPath);
        }

        lock (_sync)
        {
            string dest = Path.Combine(_profilesDir, loaded.Id + ".json");
            File.WriteAllText(dest, JsonSerializer.Serialize(loaded, _jsonOpts));
            ReloadProfilesUnsafe();
            return _profiles.Find(p => p.Id == loaded.Id) ?? loaded;
        }
    }

    public static ControllerCalibration GetCalibration(string controllerId)
    {
        if (string.IsNullOrWhiteSpace(controllerId)) return null;
        lock (_sync)
        {
            return _calibrations.TryGetValue(controllerId, out var cal) ? cal : null;
        }
    }

    public static void SaveCalibration(ControllerCalibration cal)
    {
        if (cal == null || string.IsNullOrWhiteSpace(cal.ControllerId)) return;
        lock (_sync)
        {
            _calibrations[cal.ControllerId] = cal;
            File.WriteAllText(_calFile, JsonSerializer.Serialize(_calibrations, _jsonOpts));
        }
    }

    public static void DeleteCalibration(string controllerId)
    {
        if (string.IsNullOrWhiteSpace(controllerId)) return;
        lock (_sync)
        {
            if (_calibrations.Remove(controllerId))
            {
                File.WriteAllText(_calFile, JsonSerializer.Serialize(_calibrations, _jsonOpts));
            }
        }
    }

    private static void LoadCalibrationsUnsafe()
    {
        _calibrations = new Dictionary<string, ControllerCalibration>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_calFile)) return;
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, ControllerCalibration>>(File.ReadAllText(_calFile), _jsonOpts);
            if (dict != null)
            {
                foreach (var kv in dict)
                {
                    _calibrations[kv.Key] = kv.Value;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Calibration", Loc.Pick("'calibration.json' inválido: calibrações guardadas não foram carregadas", "Invalid 'calibration.json': saved calibrations were not loaded"), ex);
        }
    }
}
