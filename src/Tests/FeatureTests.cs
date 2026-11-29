using System;
using System.Collections.Generic;
using System.Text.Json;
using BetterJoyForCemu;
using WindowsInput.Events;

namespace BetterJoy.Tests;

/// <summary>Windows actions, auto-profiles, profiles, battery estimate and HID open backoff.</summary>
public static class FeatureTests
{
    [Test]
    public static void Combo_WinG_ParsesToTwoKeys()
    {
        Assert.True(WindowsActions.TryParseCombo("combo_91+71", out KeyCode[] keys));
        Assert.SequenceEqual(new[] { (KeyCode)91, (KeyCode)71 }, keys);
    }

    [Test]
    public static void Combo_RejectsInvalidInput()
    {
        Assert.False(WindowsActions.TryParseCombo("key_44", out _), "single key is not a combo");
        Assert.False(WindowsActions.TryParseCombo("combo_", out _), "empty combo");
        Assert.False(WindowsActions.TryParseCombo("combo_91+abc", out _), "non-numeric key");
        Assert.False(WindowsActions.TryParseCombo("combo_91+999", out _), "out-of-range key");
        Assert.False(WindowsActions.TryParseCombo(null, out _), "null");
    }

    [Test]
    public static void Catalog_CombosAreAllParseable()
    {
        foreach (WindowsAction action in WindowsActions.Catalog)
        {
            if (action.Code.StartsWith("combo_", StringComparison.Ordinal))
            {
                Assert.True(WindowsActions.TryParseCombo(action.Code, out _), $"catalog entry '{action.Label}'");
            }
        }
    }

    [Test]
    public static void Find_KnownAndCustomCodes()
    {
        Assert.Equal("PrintScreen", WindowsActions.Find("key_44").Label);
        Assert.Equal(WindowsActions.None, WindowsActions.Find(null).Code);
        Assert.True(WindowsActions.Find("key_123").Label.StartsWith(Loc.Pick("Personalizado", "Custom"), StringComparison.Ordinal),
            "unknown code is shown as custom in the active language");
    }

    [Test]
    public static void AutoProfile_MatchesNameWithOrWithoutExeOrPath()
    {
        Assert.True(AutoProfileService.MatchesApp("Cemu.exe", "cemu.exe"));
        Assert.True(AutoProfileService.MatchesApp("cemu", "Cemu.exe"));
        Assert.True(AutoProfileService.MatchesApp(@"C:\Games\Cemu\Cemu.exe", "Cemu.exe"));
        Assert.False(AutoProfileService.MatchesApp("Cemu.exe", "Ryujinx.exe"));
        Assert.False(AutoProfileService.MatchesApp("", "Cemu.exe"));
    }

    [Test]
    public static void Profile_CloneIsDeep()
    {
        var original = new ControllerProfile { Id = "x", Name = "X", AutoApps = new List<string> { "a.exe" } };
        ControllerProfile copy = original.Clone();
        copy.AutoApps.Add("b.exe");
        copy.Name = "Y";
        Assert.Equal(1, original.AutoApps.Count, "original AutoApps");
        Assert.Equal("X", original.Name, "original Name");
    }

    [Test]
    public static void Profile_JsonRoundTripKeepsNewFields()
    {
        var p = new ControllerProfile
        {
            Id = "t", Name = "T", OutputMode = VirtualOutputMode.DualShock4,
            CaptureMapping = "combo_91+71", AutoApps = new List<string> { "Cemu.exe" }
        };
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        ControllerProfile back = JsonSerializer.Deserialize<ControllerProfile>(JsonSerializer.Serialize(p, opts), opts);
        Assert.Equal(VirtualOutputMode.DualShock4, back.OutputMode);
        Assert.Equal("combo_91+71", back.CaptureMapping);
        Assert.SequenceEqual(new[] { "Cemu.exe" }, back.AutoApps);
    }

    [Test]
    public static void Profile_OldJsonWithoutAutoAppsStillLoads()
    {
        ControllerProfile p = JsonSerializer.Deserialize<ControllerProfile>("{\"Id\":\"old\",\"Name\":\"Old\"}");
        Assert.NotNull(p.AutoApps, "AutoApps");
        Assert.Equal(0, p.AutoApps.Count);
    }

    [Test]
    public static void Battery_EstimatesFromDischargeRate()
    {
        string id = "test-" + Guid.NewGuid();
        DateTime t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        BatteryTracker.Record(id, 100, false, t0);
        BatteryTracker.Record(id, 75, false, t0.AddHours(1));
        TimeSpan? left = BatteryTracker.EstimateRemaining(id);
        Assert.NotNull(left, "estimate");
        Assert.Near(3.0, left.Value.TotalHours, 0.01, "hours left at 25%/h with 75%");
    }

    [Test]
    public static void Battery_NoEstimateWhileChargingOrTooLittleHistory()
    {
        string id = "test-" + Guid.NewGuid();
        DateTime t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        BatteryTracker.Record(id, 100, false, t0);
        BatteryTracker.Record(id, 75, false, t0.AddMinutes(2));
        Assert.Null(BatteryTracker.EstimateRemaining(id), "under 10 min of history");

        BatteryTracker.Record(id, 75, true, t0.AddMinutes(30));
        Assert.Null(BatteryTracker.EstimateRemaining(id), "charging");
        Assert.Equal(1, BatteryTracker.GetHistory(id).Count, "charging resets discharge history");
    }

    [Test]
    public static void OpenBackoff_DoublesAndCapsAt30s()
    {
        Assert.Equal(0L, JoyconManager.BackoffDelayMs(0));
        Assert.Equal(3000L, JoyconManager.BackoffDelayMs(1));
        Assert.Equal(6000L, JoyconManager.BackoffDelayMs(2));
        Assert.Equal(12000L, JoyconManager.BackoffDelayMs(3));
        Assert.Equal(24000L, JoyconManager.BackoffDelayMs(4));
        Assert.Equal(30000L, JoyconManager.BackoffDelayMs(5));
        Assert.Equal(30000L, JoyconManager.BackoffDelayMs(50));
    }
}
