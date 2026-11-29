using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Timers;
using BetterJoyForCemu.Collections;

namespace BetterJoyForCemu;

public class JoyconManager
{
    public bool EnableIMU = true;
    public bool EnableLocalize;

    private const ushort vendor_id = 0x057E; // 1406
    private const ushort product_l = 0x2006; // 8198
    private const ushort product_r = 0x2007; // 8199
    private const ushort product_pro = 0x2009; // 8201
    private const ushort product_snes = 0x2017; // 8215

    private static JoyconManager instance;
    public MainForm form;
    private System.Timers.Timer controllerCheck;
    private int _scanning;
    // HID paths that failed to open (usually held exclusively by Steam/DS4Windows): exponential backoff
    // so we neither hammer the port nor spam the log every scan.
    private readonly record struct OpenBackoff(long BlockedUntil, int Failures);
    private readonly Dictionary<string, OpenBackoff> _openCooldown = new(StringComparer.OrdinalIgnoreCase);
    private const int OpenBackoffBaseMs = 3000;
    private const int OpenBackoffMaxMs = 30000;

    // Device-arrival scan (WM_DEVICECHANGE), debounced because Windows sends a burst of notifications per device.
    private const int DeviceChangeDebounceMs = 400;
    private System.Threading.Timer _deviceChangeTimer;

    public ConcurrentList<Joycon> j { get; private set; }
    public static JoyconManager Instance => instance;

    public void Awake()
    {
        instance = this;
        j = new ConcurrentList<Joycon>();
        HIDapi.EnsureLoaded();
        HIDapi.hid_init();
    }

    public void Start()
    {
        controllerCheck = new System.Timers.Timer(1500.0);
        controllerCheck.Elapsed += CheckForNewControllersTime;
        controllerCheck.Start();
    }

    private bool ControllerAlreadyAdded(string path, string serial)
    {
        foreach (Joycon item in j.ToArray())
        {
            if (string.Equals(item.path, path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // Avoid opening two HID paths for the same Bluetooth device simultaneously.
            if (!string.IsNullOrEmpty(serial) && serial != "000000000001" &&
                string.Equals(item.serial_number, serial, StringComparison.OrdinalIgnoreCase) &&
                item.state > Joycon.state_.DROPPED)
            {
                return true;
            }
        }
        return false;
    }

    private void CleanUp()
    {
        var toRemove = new List<Joycon>();
        foreach (Joycon item in j.ToArray())
        {
            if (item.state != Joycon.state_.DROPPED) continue;

            if (item.other != null)
            {
                item.other.other = null;
            }
            item.Detach(close: true);
            toRemove.Add(item);

            if (form != null && !form.IsDisposed && form.IsHandleCreated)
            {
                form.ClearControllerSlot(item);
                form.AppendTextBox(Loc.Pick($"Comando removido ({item.DisplayName}). Pronto a voltar a ligar.\r\n", $"Removed dropped controller ({item.DisplayName}). Ready to reconnect.\r\n"));
            }
            Notifications.ControllerDisconnected(item.DisplayName);
        }

        foreach (Joycon dead in toRemove)
        {
            j.Remove(dead);
        }

        if (toRemove.Count > 0)
        {
            form?.RefreshStatusSummary();
        }
    }

    private void CheckForNewControllersTime(object source, ElapsedEventArgs e)
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0)
        {
            return;
        }
        try
        {
            CleanUp();
            if (Config.IntValue("ProgressiveScan") == 1)
            {
                CheckForNewControllersInternal();
            }
        }
        finally
        {
            Interlocked.Exchange(ref _scanning, 0);
        }
    }

    public void CheckForNewControllers()
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0)
        {
            return;
        }
        try
        {
            CleanUp();
            CheckForNewControllersInternal();
        }
        finally
        {
            Interlocked.Exchange(ref _scanning, 0);
        }
    }

    private static ushort TypeToProdId(byte type) => type switch
    {
        1 => product_pro,
        2 => product_l,
        3 => product_r,
        _ => 0
    };

    private static bool IsGamepadHidCollection(ushort usagePage, ushort usage)
    {
        if (usagePage == 0) return true;
        return usagePage == 0x01 && (usage == 0x05 || usage == 0x04);
    }

    private static bool IsKeyboardOrMouseCollection(ushort usagePage, ushort usage)
    {
        return usagePage == 0x01 && (usage == 0x02 || usage == 0x06 || usage == 0x07);
    }

    /// <summary>Next free DSU slot (0-3) across Nintendo and PlayStation controllers.</summary>
    public int AllocatePadId() => GetNextFreePadId();

    private int GetNextFreePadId()
    {
        var used = new HashSet<int>();
        foreach (Joycon item in j.ToArray())
        {
            used.Add(item.PadId);
        }
        if (Program.sony != null)
        {
            foreach (SonyController pad in Program.sony.Pads) used.Add(pad.PadId);
        }
        for (int id = 0; id < 4; id++)
        {
            if (!used.Contains(id)) return id;
        }
        return j.Count;
    }

    private void CheckForNewControllersInternal()
    {
        bool left = false;
        IntPtr ptr = HIDapi.hid_enumerate(0, 0);
        IntPtr root = ptr;
        bool addedAny = false;

        try
        {
            while (ptr != IntPtr.Zero)
            {
                _3rdPartyControllers.SController customMatch = null;
                var info = Marshal.PtrToStructure<HIDapi.hid_device_info>(ptr);

                if (string.IsNullOrEmpty(info.path))
                {
                    ptr = info.next;
                    continue;
                }

                string serial = HIDapi.ExtractMacOrSerial(info.serial_number, info.path);
                bool isOfficialNintendo = info.vendor_id == vendor_id &&
                    (info.product_id == product_l || info.product_id == product_r ||
                     info.product_id == product_pro || info.product_id == product_snes);

                foreach (_3rdPartyControllers.SController thirdPartyCon in Program.thirdPartyCons.ToArray())
                {
                    if (info.vendor_id == thirdPartyCon.vendor_id && info.product_id == thirdPartyCon.product_id)
                    {
                        bool serialMatch = thirdPartyCon.matchAnySerial ||
                                           thirdPartyCon.serial_number == "*" ||
                                           string.Equals(serial, thirdPartyCon.serial_number, StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(info.serial_number ?? "", thirdPartyCon.serial_number ?? "", StringComparison.OrdinalIgnoreCase);
                        if (serialMatch)
                        {
                            customMatch = thirdPartyCon;
                            break;
                        }
                    }
                }

                bool validController = (isOfficialNintendo && IsGamepadHidCollection(info.usage_page, info.usage)) ||
                                       (customMatch != null && !IsKeyboardOrMouseCollection(info.usage_page, info.usage));

                ushort prodId = customMatch == null ? info.product_id : TypeToProdId(customMatch.type);
                if (!validController || prodId == 0 || ControllerAlreadyAdded(info.path, serial))
                {
                    ptr = info.next;
                    continue;
                }

                if (IsInOpenBackoff(info.path))
                {
                    ptr = info.next;
                    continue;
                }

                bool isBt = HIDapi.IsBluetoothPath(info.path);
                string transport = isBt ? "Bluetooth" : "USB";

                switch (prodId)
                {
                    case product_l:
                        left = true;
                        form?.AppendTextBox(Loc.Pick($"Joy-Con esquerdo ligado ({transport}).\r\n", $"Left Joy-Con connected ({transport}).\r\n"));
                        break;
                    case product_r:
                        left = false;
                        form?.AppendTextBox(Loc.Pick($"Joy-Con direito ligado ({transport}).\r\n", $"Right Joy-Con connected ({transport}).\r\n"));
                        break;
                    case product_pro:
                        left = true;
                        form?.AppendTextBox(Loc.Pick($"Pro Controller ligado ({transport}).\r\n", $"Pro Controller connected ({transport}).\r\n"));
                        break;
                    case product_snes:
                        left = true;
                        form?.AppendTextBox(Loc.Pick($"Comando SNES ligado ({transport}).\r\n", $"SNES Controller connected ({transport}).\r\n"));
                        break;
                }

                if (Program.useHIDG)
                {
                    try
                    {
                        string payload = "hwids=HID\\" + info.path.Split('#')[1].ToUpperInvariant();
                        using var content = new StringContent(payload, Encoding.UTF8, "application/x-www-form-urlencoded");
                        using var resp = Program.Http.PostAsync("http://localhost:26762/api/v1/hidguardian/affected/add/", content).GetAwaiter().GetResult();
                    }
                    catch
                    {
                        form?.AppendTextBox(Loc.Pick("Não foi possível adicionar o comando à lista da HidGuardian.\r\n", "Unable to add controller to HidGuardian block-list.\r\n"));
                    }
                }

                IntPtr handle = HIDapi.hid_open_path(info.path);
                if (handle == IntPtr.Zero)
                {
                    RegisterOpenFailure(info.path, transport);
                    ptr = info.next;
                    continue;
                }
                _openCooldown.Remove(info.path);

                if (HidHideHelper.AutoHideEnabled)
                {
                    string hidPath = info.path;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        string msg = HidHideHelper.HideControllerForOtherApps(hidPath);
                        if (msg != null) form?.AppendTextBox(msg + "\r\n");
                    });
                }

                HIDapi.hid_set_nonblocking(handle, 1);

                bool isPro = prodId == product_pro;
                bool isSnes = prodId == product_snes;
                int padId = GetNextFreePadId();
                var joycon = new Joycon(handle, EnableIMU, EnableLocalize & EnableIMU, 0.05f, left, info.path, serial, padId, isPro, isSnes, customMatch != null)
                {
                    form = form,
                    VendorId = info.vendor_id,
                    ProductId = info.product_id
                };

                byte[] macBytes = new byte[6];
                if (serial.Length >= 12)
                {
                    try
                    {
                        for (int k = 0; k < 6; k++)
                        {
                            macBytes[k] = byte.Parse(serial.Substring(k * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        }
                        joycon.PadMacAddress = new PhysicalAddress(macBytes);
                    }
                    catch (FormatException)
                    {
                        // Serial is not a MAC (some third-party pads): keep the zero MAC, nothing depends on it.
                    }
                }

                j.Add(joycon);
                addedAny = true;
                Notifications.ControllerConnected(joycon.DisplayName, transport);

                if (form != null && !form.IsDisposed && form.IsHandleCreated)
                {
                    form.AssignControllerSlot(joycon, prodId);
                }

                ptr = info.next;
            }
        }
        finally
        {
            if (root != IntPtr.Zero)
            {
                HIDapi.hid_free_enumeration(root);
            }
        }

        if (addedAny)
        {
            AutoPairJoycons();
        }

        bool homeLight = AppSettings.GetBool("HomeLEDOn", true);
        foreach (Joycon item in j.ToArray())
        {
            if (item.state != Joycon.state_.NOT_ATTACHED) continue;

            try { item.out_xbox?.Connect(); }
            catch (Exception ex) { AppLog.Warn("ViGEm", Loc.Pick($"{item.DisplayName}: não foi possível criar o comando virtual Xbox 360", $"{item.DisplayName}: could not create the virtual Xbox 360 pad"), ex); }
            try { item.out_ds4?.Connect(); }
            catch (Exception ex) { AppLog.Warn("ViGEm", Loc.Pick($"{item.DisplayName}: não foi possível criar o comando virtual DS4", $"{item.DisplayName}: could not create the virtual DS4 pad"), ex); }

            try
            {
                item.Attach();
            }
            catch (Exception ex)
            {
                AppLog.Warn("HID", Loc.Pick($"{item.DisplayName}: falha a iniciar o comando; vai ser removido e tentado de novo", $"{item.DisplayName}: failed to start the controller; it will be removed and retried"), ex);
                item.state = Joycon.state_.DROPPED;
                continue;
            }

            item.SetHomeLight(homeLight);
            var savedCal = ProfileManager.GetCalibration(item.serial_number) ?? ProfileManager.GetCalibration(item.PadMacAddress?.ToString());
            if (savedCal != null)
            {
                item.ApplyCalibration(savedCal);
            }
            ControllerProfile effective = ProfileManager.GetProfileFor(item.serial_number);
            if (effective != null)
            {
                item.ApplyProfile(effective);
            }
            item.Begin();
            if (form != null && form.allowCalibration)
            {
                item.getActiveData();
            }
            form?.UpdateControllerCard(item);
        }

        if (addedAny)
        {
            form?.RefreshStatusSummary();
        }
    }

    /// <summary>3s, 6s, 12s, 24s, then capped at 30s.</summary>
    internal static long BackoffDelayMs(int failures) =>
        failures <= 0 ? 0 : Math.Min(OpenBackoffBaseMs * (1L << Math.Min(failures - 1, 4)), OpenBackoffMaxMs);

    private bool IsInOpenBackoff(string path) =>
        _openCooldown.TryGetValue(path, out OpenBackoff backoff) && Environment.TickCount64 < backoff.BlockedUntil;

    private void RegisterOpenFailure(string path, string transport)
    {
        int failures = _openCooldown.TryGetValue(path, out OpenBackoff previous) ? previous.Failures + 1 : 1;
        long delayMs = BackoffDelayMs(failures);
        _openCooldown[path] = new OpenBackoff(Environment.TickCount64 + delayMs, failures);

        // Log on the first failure and once more when the backoff reaches its ceiling, not on every scan.
        bool justHitCeiling = delayMs == OpenBackoffMaxMs && BackoffDelayMs(failures - 1) < OpenBackoffMaxMs;
        if (failures == 1 || justHitCeiling)
        {
            form?.AppendTextBox(Loc.Pick($"Não foi possível abrir o comando ({transport}) — feche apps em conflito (ex.: Steam, DS4Windows) ", $"Unable to open HID path ({transport}) - close conflicting apps (e.g. Steam, DS4Windows) ") +
                                Loc.Pick($"ou verifique as permissões. Nova tentativa a cada {delayMs / 1000}s.\r\n", $"or check permissions. Retrying every {delayMs / 1000}s.\r\n"));
        }
    }

    /// <summary>
    /// Called on WM_DEVICECHANGE: scans shortly after a device appears instead of waiting for the next timer tick,
    /// so a controller woken with a button press (or Home) shows up almost immediately.
    /// </summary>
    public void NotifyDeviceChange()
    {
        ThreadPool.QueueUserWorkItem(_ => Program.sony?.Scan());
        if (_deviceChangeTimer == null)
        {
            _deviceChangeTimer = new System.Threading.Timer(_ => CheckForNewControllers(), null,
                DeviceChangeDebounceMs, System.Threading.Timeout.Infinite);
            return;
        }
        _deviceChangeTimer.Change(DeviceChangeDebounceMs, System.Threading.Timeout.Infinite);
    }

    public void TriggerCleanUp()
    {
        CleanUp();
    }

    public void PowerOffAll()
    {
        foreach (Joycon item in j.ToArray())
        {
            item.PowerOff();
        }
        CleanUp();
    }

    /// <summary>
    /// Applies the global profile to every controller that does not have its own profile pinned
    /// (pinned controllers keep their assigned profile).
    /// </summary>
    public void ApplyProfileToAll(ControllerProfile profile)
    {
        foreach (Joycon item in j.ToArray())
        {
            item.ApplyProfile(ProfileManager.GetAssignedProfile(item.serial_number) ?? profile);
        }
        form?.RefreshStatusSummary();
    }

    /// <summary>Re-applies the effective profile (assigned or global) to one controller.</summary>
    public void ApplyEffectiveProfile(Joycon item)
    {
        if (item == null) return;
        item.ApplyProfile(ProfileManager.GetProfileFor(item.serial_number));
        form?.UpdateControllerCard(item);
        form?.RefreshStatusSummary();
    }

    public void SetInactivityTimeoutAll(int minutes)
    {
        foreach (Joycon item in j.ToArray())
        {
            item.SetInactivityTimeout(minutes);
        }
    }

    private void AutoPairJoycons()
    {
        Joycon pending = null;
        foreach (Joycon item in j.ToArray())
        {
            if (item.isPro || (item.other != null && item.other != item)) continue;
            if (pending == null)
            {
                pending = item;
                continue;
            }
            if (pending.isLeft == item.isLeft || item.other != null) continue;

            pending.other = item;
            item.other = pending;

            // Best-effort: the pair's other half takes over output.
            try { pending.out_xbox?.Disconnect(); } catch (Exception ex) { AppLog.Warn("ViGEm", "Disconnect after Joy-Con pairing failed", ex, toUi: false); }
            try { pending.out_ds4?.Disconnect(); } catch (Exception ex) { AppLog.Warn("ViGEm", "Disconnect after Joy-Con pairing failed", ex, toUi: false); }
            pending.out_xbox = null;
            pending.out_ds4 = null;

            form?.UpdateControllerCard(pending);
            form?.UpdateControllerCard(item);
            pending = null;
        }
    }

    public void OnApplicationQuit()
    {
        bool autoOff = AppSettings.GetBool("AutoPowerOff", false);
        foreach (Joycon item in j.ToArray())
        {
            if (autoOff)
            {
                item.PowerOff();
            }
            item.Detach(close: true);
        }
        controllerCheck?.Stop();
        _deviceChangeTimer?.Dispose();
        HidHideHelper.UnhideAll();
        controllerCheck?.Dispose();
        HIDapi.hid_exit();
    }
}
