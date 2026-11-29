using System;
using System.Collections.Generic;
using System.Threading;

namespace BetterJoyForCemu;

/// <summary>
/// Periodically looks for controllers in Sync (pairing) mode nearby that Windows does not know yet, and raises
/// <see cref="ControllerFound"/> so the app can offer to pair them without opening the Bluetooth window.
/// A Bluetooth inquiry adds latency to controllers already connected over Bluetooth, so the watcher skips its
/// scan while any controller is in use over Bluetooth or the Bluetooth window is open (that window scans itself).
/// </summary>
public sealed class SyncModeWatcher : IDisposable
{
    public const string SettingKey = "DetectSyncMode";
    private const int IntervalMs = 30000;
    private const byte InquiryMultiplier = 2;            // ~2.6 s inquiry
    private static readonly TimeSpan RenotifyAfter = TimeSpan.FromMinutes(10);

    private readonly Timer _timer;
    private readonly Dictionary<ulong, DateTime> _offered = new();
    private int _scanning;

    /// <summary>Set by the Bluetooth window while it is open.</summary>
    public static volatile bool PauseScanning;

    public event Action<BluetoothDeviceEntry> ControllerFound;

    public SyncModeWatcher()
    {
        _timer = new Timer(_ => Scan(), null, IntervalMs, IntervalMs);
    }

    private void Scan()
    {
        if (!AppSettings.GetBool(SettingKey, true) || PauseScanning) return;
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0) return;
        try
        {
            if (AnyBluetoothControllerInUse()) return;
            if (!BluetoothManager.GetLocalRadioInfo().Available) return;

            foreach (BluetoothDeviceEntry dev in BluetoothManager.GetBluetoothDevices(
                         issueInquiry: true, timeoutMultiplier: InquiryMultiplier, includeBle: false))
            {
                if (!IsNewSyncModeController(dev)) continue;
                lock (_offered)
                {
                    if (_offered.TryGetValue(dev.Address, out DateTime when) && DateTime.UtcNow - when < RenotifyAfter) continue;
                    _offered[dev.Address] = DateTime.UtcNow;
                }
                ControllerFound?.Invoke(dev);
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            AppLog.Warn("SyncWatcher", "Pesquisa de comandos em modo Sync falhou", ex, toUi: false);
        }
        finally
        {
            Interlocked.Exchange(ref _scanning, 0);
        }
    }

    /// <summary>A controller Windows has never paired: it only shows up in an inquiry while in Sync mode.</summary>
    public static bool IsNewSyncModeController(BluetoothDeviceEntry dev) =>
        dev != null && dev.IsController && !dev.Remembered && !dev.Authenticated && !dev.Connected && dev.Address != 0;

    private static bool AnyBluetoothControllerInUse()
    {
        if (Program.mgr?.j == null) return false;
        foreach (Joycon jc in Program.mgr.j.ToArray())
        {
            if (jc.state > Joycon.state_.DROPPED && HIDapi.IsBluetoothPath(jc.path)) return true;
        }
        return false;
    }

    /// <summary>Forget an address (e.g. after pairing failed) so it can be offered again on the next scan.</summary>
    public void Forget(ulong address)
    {
        lock (_offered) _offered.Remove(address);
    }

    public void Dispose() => _timer.Dispose();
}
