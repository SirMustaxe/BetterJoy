using System;
using System.Collections.Generic;

namespace BetterJoyForCemu;

/// <summary>One battery reading.</summary>
public readonly record struct BatterySample(DateTime TimeUtc, int Percent, bool Charging);

/// <summary>
/// Keeps a short battery history per controller (by serial/MAC) and estimates the remaining runtime from the
/// discharge rate. The controller reports battery in coarse steps (~25%), so the estimate needs at least
/// ~10 minutes of discharge history and is shown as approximate.
/// </summary>
public static class BatteryTracker
{
    private const int MaxSamples = 360;                      // 1 hour at one sample per 10 s
    private static readonly TimeSpan MinWindow = TimeSpan.FromMinutes(10);
    private static readonly object Sync = new();
    private static readonly Dictionary<string, List<BatterySample>> History = new(StringComparer.OrdinalIgnoreCase);

    public static void Record(string controllerId, int percent, bool charging) =>
        Record(controllerId, percent, charging, DateTime.UtcNow);

    /// <summary>Overload with an explicit timestamp (used by tests to simulate elapsed time).</summary>
    internal static void Record(string controllerId, int percent, bool charging, DateTime timeUtc)
    {
        if (string.IsNullOrWhiteSpace(controllerId) || percent < 0) return;
        lock (Sync)
        {
            if (!History.TryGetValue(controllerId, out List<BatterySample> list))
            {
                list = new List<BatterySample>();
                History[controllerId] = list;
            }
            // Charging resets the discharge history: the old slope no longer applies.
            if (list.Count > 0 && list[^1].Charging != charging) list.Clear();
            list.Add(new BatterySample(timeUtc, percent, charging));
            if (list.Count > MaxSamples) list.RemoveRange(0, list.Count - MaxSamples);
        }
    }

    /// <summary>Records every connected controller; called from the main window's periodic status timer.</summary>
    public static void SampleAll()
    {
        if (Program.mgr?.j == null) return;
        foreach (Joycon jc in Program.mgr.j.ToArray())
        {
            try
            {
                JoyconTelemetry t = jc.GetTelemetry();
                Record(t.SerialNumber, t.BatteryPercent, t.IsCharging);
                Notifications.CheckBattery(jc, t);
            }
            catch (InvalidOperationException)
            {
                // Controller dropped while sampling; it will be sampled again if it reconnects.
            }
        }
    }

    public static IReadOnlyList<BatterySample> GetHistory(string controllerId)
    {
        lock (Sync)
        {
            return History.TryGetValue(controllerId ?? "", out List<BatterySample> list)
                ? list.ToArray()
                : Array.Empty<BatterySample>();
        }
    }

    /// <summary>Estimated time left, or null while charging / without enough discharge history.</summary>
    public static TimeSpan? EstimateRemaining(string controllerId)
    {
        IReadOnlyList<BatterySample> samples = GetHistory(controllerId);
        if (samples.Count < 2 || samples[^1].Charging) return null;

        BatterySample first = samples[0];
        BatterySample last = samples[^1];
        TimeSpan window = last.TimeUtc - first.TimeUtc;
        int dropped = first.Percent - last.Percent;
        if (window < MinWindow || dropped <= 0) return null;

        double percentPerHour = dropped / window.TotalHours;
        return TimeSpan.FromHours(last.Percent / percentPerHour);
    }

    /// <summary>Short text such as "≈ 4 h 30 min restantes (últimos 45 min: 100% → 75%)".</summary>
    public static string Describe(string controllerId)
    {
        IReadOnlyList<BatterySample> samples = GetHistory(controllerId);
        if (samples.Count == 0) return Loc.Pick("Autonomia: a recolher dados…", "Runtime: collecting data…");
        if (samples[^1].Charging) return Loc.Pick("Autonomia: a carregar.", "Runtime: charging.");

        TimeSpan? left = EstimateRemaining(controllerId);
        int minutes = (int)(samples[^1].TimeUtc - samples[0].TimeUtc).TotalMinutes;
        string trend = Loc.Pick($"últimos {minutes} min: {samples[0].Percent}% → {samples[^1].Percent}%", $"last {minutes} min: {samples[0].Percent}% → {samples[^1].Percent}%");
        if (left == null) return Loc.Pick($"Autonomia: a estimar ({trend}).", $"Runtime: estimating ({trend}).");
        return Loc.Pick($"Autonomia: ≈ {(int)left.Value.TotalHours} h {left.Value.Minutes:00} min ({trend}).", $"Runtime: ≈ {(int)left.Value.TotalHours} h {left.Value.Minutes:00} min ({trend}).");
    }
}
