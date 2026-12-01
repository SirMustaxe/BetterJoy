using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using BetterJoyForCemu.Controller;

namespace BetterJoyForCemu;

/// <summary>
/// Finds DualShock 4 / DualSense controllers over HID (USB or Bluetooth), opens them as <see cref="SonyController"/>
/// and removes them when they disconnect. Enabled with the "PlayStationSupport" setting.
/// </summary>
public sealed class SonyPadManager : IDisposable
{
    public const string EnabledKey = "PlayStationSupport";
    public const string VirtualXboxKey = "PlayStationVirtualXbox";
    private const int ScanIntervalMs = 2000;
    private const int OpenRetryMs = 10000;

    private readonly object _sync = new();
    private readonly List<SonyController> _pads = new();
    private readonly Dictionary<string, long> _openFailedUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _timer;
    private readonly Func<int> _allocatePadId;
    private int _scanning;

    public SonyPadManager(Func<int> allocatePadId)
    {
        _allocatePadId = allocatePadId;
        _timer = new Timer(_ => Scan(), null, 500, ScanIntervalMs);
    }

    public IReadOnlyList<SonyController> Pads
    {
        get { lock (_sync) return _pads.ToArray(); }
    }

    public void Scan()
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0) return;
        try
        {
            RemoveDropped();
            if (!AppSettings.GetBool(EnabledKey, true)) return;
            OpenNewControllers();
        }
        finally
        {
            Interlocked.Exchange(ref _scanning, 0);
        }
    }

    private void RemoveDropped()
    {
        List<SonyController> dropped;
        lock (_sync)
        {
            dropped = _pads.Where(p => p.Dropped).ToList();
            foreach (SonyController p in dropped) _pads.Remove(p);
        }
        foreach (SonyController p in dropped)
        {
            p.Dispose();
            Program.mgr?.form?.ClearSonySlot(p);
            Program.mgr?.form?.AppendTextBox(Loc.Pick($"{p.DisplayName} desligado.\r\n", $"{p.DisplayName} disconnected.\r\n"));
            Notifications.ControllerDisconnected(p.DisplayName);
        }
    }

    private void OpenNewControllers()
    {
        IntPtr root = HIDapi.hid_enumerate(SonyReportParser.SonyVendorId, 0);
        try
        {
            for (IntPtr ptr = root; ptr != IntPtr.Zero;)
            {
                var info = Marshal.PtrToStructure<HIDapi.hid_device_info>(ptr);
                ptr = info.next;

                SonyModel? model = SonyReportParser.ModelFor(info.vendor_id, info.product_id);
                if (model == null || string.IsNullOrEmpty(info.path) || IsOpen(info.path) || InRetryWait(info.path)) continue;
                // Only the gamepad collection (usage page 1, usage 5); skip audio/touchpad/vendor interfaces.
                if (info.usage_page != 0 && !(info.usage_page == 0x01 && info.usage == 0x05)) continue;

                IntPtr handle = HIDapi.hid_open_path(info.path);
                if (handle == IntPtr.Zero)
                {
                    lock (_sync) _openFailedUntil[info.path] = Environment.TickCount64 + OpenRetryMs;
                    AppLog.Warn("Sony", Loc.Pick(
                        "Comando PlayStation encontrado mas ocupado por outra app (ex.: Steam, DS4Windows)",
                        "PlayStation controller found but held by another app (e.g. Steam, DS4Windows)"));
                    continue;
                }

                string serial = HIDapi.ExtractMacOrSerial(info.serial_number, info.path);
                var pad = new SonyController(handle, model.Value, info.path, serial, _allocatePadId());
                pad.Start(AppSettings.GetBool(VirtualXboxKey, false));
                lock (_sync) _pads.Add(pad);

                string gyro = pad.HasCalibration
                    ? Loc.Pick("giroscópio calibrado", "gyro calibrated")
                    : Loc.Pick("giroscópio com escala de fábrica", "gyro at factory scale");
                Program.mgr?.form?.AppendTextBox(Loc.Pick($"{pad.DisplayName} ligado ({gyro}).\r\n", $"{pad.DisplayName} connected ({gyro}).\r\n"));
                Notifications.ControllerConnected(pad.DisplayName, pad.IsBluetooth ? "Bluetooth" : "USB");
                Program.mgr?.form?.AssignSonySlot(pad);
            }
        }
        finally
        {
            if (root != IntPtr.Zero) HIDapi.hid_free_enumeration(root);
        }
    }

    private bool IsOpen(string path)
    {
        lock (_sync) return _pads.Any(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    private bool InRetryWait(string path)
    {
        lock (_sync) return _openFailedUntil.TryGetValue(path, out long until) && Environment.TickCount64 < until;
    }

    public void SetInactivityTimeoutAll(int minutes)
    {
        foreach (SonyController p in Pads) p.SetInactivityTimeout(minutes);
    }

    /// <summary>Battery alerts and history for every PlayStation controller (called every 10 s).</summary>
    public void SampleBatteries()
    {
        foreach (SonyController p in Pads)
        {
            int percent = p.BatteryPercent;
            if (percent < 0) continue;
            BatteryTracker.Record(p.Serial, percent, p.Charging);
            Notifications.CheckBattery(p.Serial, p.DisplayName, SonyReportParser.ToBatteryLevel(percent), p.Charging);
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (SonyController p in Pads) p.Dispose();
        lock (_sync) _pads.Clear();
    }
}
