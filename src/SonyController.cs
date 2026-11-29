using System;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Threading;
using BetterJoyForCemu.Controller;

namespace BetterJoyForCemu;

/// <summary>
/// A DualShock 4 or DualSense read directly over HID. Feeds the DSU motion server (gyro for Cemu, Yuzu, Ryujinx,
/// Dolphin...), battery alerts, the active profile's Windows actions on PS (Home action) and Create/Share
/// (Capture action), and optionally a virtual Xbox 360 pad for games without PlayStation support.
/// </summary>
public sealed class SonyController : IMotionPad, IDisposable
{
    private const int ReadTimeoutMs = 100;
    private const int ReportBufferSize = 128;
    private const int DropAfterFailures = 30; // ~3 s of failed reads
    private const ulong MicrosecondsPerReport = 4000;

    private readonly object _hidLock = new();
    private readonly object _stateLock = new();
    private IntPtr _handle;
    private Thread _thread;
    private volatile bool _running;
    private SonyState _state = new();
    private OutputControllerXbox360 _virtualXbox;
    private bool _prevPs, _prevShare;
    private int _packets;
    private ulong _timestamp;

    public SonyModel Model { get; }
    public string Path { get; }
    public bool IsBluetooth { get; }
    public string Serial { get; }
    public int PadId { get; set; }
    public PhysicalAddress PadMacAddress { get; }
    public bool Dropped { get; private set; }

    public string DisplayName => (Model == SonyModel.DualSense ? "DualSense" : "DualShock 4") + (IsBluetooth ? " (Bluetooth)" : " (USB)");

    public int BatteryPercent
    {
        get { lock (_stateLock) return _state.BatteryPercent; }
    }

    public bool Charging
    {
        get { lock (_stateLock) return _state.Charging; }
    }

    public SonyController(IntPtr handle, SonyModel model, string path, string serial, int padId)
    {
        _handle = handle;
        Model = model;
        Path = path;
        Serial = serial ?? string.Empty;
        PadId = padId;
        IsBluetooth = HIDapi.IsBluetoothPath(path);
        PadMacAddress = ParseMac(Serial);
    }

    public void Start(bool virtualXbox)
    {
        if (IsBluetooth) EnableFullReports();
        if (virtualXbox && Program.emClient != null)
        {
            try
            {
                _virtualXbox = new OutputControllerXbox360();
                _virtualXbox.Connect();
            }
            catch (Exception ex)
            {
                AppLog.Warn("ViGEm", $"{DisplayName}: virtual Xbox 360 pad unavailable", ex);
                _virtualXbox = null;
            }
        }
        _running = true;
        _thread = new Thread(PollLoop) { IsBackground = true, Name = "BetterJoy-Sony-" + PadId };
        _thread.Start();
    }

    /// <summary>Bluetooth controllers send reduced reports until a calibration feature report is read.</summary>
    private void EnableFullReports()
    {
        var buf = new byte[SonyReportParser.FullReportFeatureLength(Model)];
        buf[0] = SonyReportParser.FullReportFeatureId(Model);
        lock (_hidLock)
        {
            if (_handle == IntPtr.Zero) return;
            if (HIDapi.hid_get_feature_report(_handle, buf, new UIntPtr((uint)buf.Length)) < 0)
            {
                AppLog.Warn("Sony", $"{DisplayName}: could not enable full reports (motion data unavailable)", toUi: false);
            }
        }
    }

    private void PollLoop()
    {
        var buf = new byte[ReportBufferSize];
        int failures = 0;
        while (_running)
        {
            int read;
            lock (_hidLock)
            {
                if (_handle == IntPtr.Zero) break;
                read = HIDapi.hid_read_timeout(_handle, buf, new UIntPtr((uint)buf.Length), ReadTimeoutMs);
            }
            if (read < 0)
            {
                if (++failures >= DropAfterFailures) break;
                continue;
            }
            failures = 0;
            if (read == 0) continue;

            SonyState s = SonyReportParser.Parse(Model, buf, read);
            if (s == null) continue;
            OnState(s);
        }
        Dropped = true;
    }

    private void OnState(SonyState s)
    {
        lock (_stateLock)
        {
            // Reduced Bluetooth reports carry no battery/motion: keep the last known values.
            if (s.BatteryPercent < 0)
            {
                s.BatteryPercent = _state.BatteryPercent;
                s.Charging = _state.Charging;
            }
            _state = s;
            _packets++;
            _timestamp += MicrosecondsPerReport;
        }

        ControllerProfile profile = ProfileManager.GetProfileFor(Serial);
        if (s.PS && !_prevPs) WindowsActions.Trigger(profile?.HomeMapping);
        if (s.Share && !_prevShare) WindowsActions.Trigger(profile?.CaptureMapping);
        _prevPs = s.PS;
        _prevShare = s.Share;

        try
        {
            _virtualXbox?.UpdateInput(ToXbox(s));
        }
        catch (Exception ex)
        {
            AppLog.Warn("ViGEm", $"{DisplayName}: virtual Xbox 360 update failed", ex, toUi: false);
        }

        if (s.HasMotion) Program.server?.NewReportIncoming(this);
    }

    private static OutputControllerXbox360InputState ToXbox(SonyState s) => new()
    {
        a = s.Cross, b = s.Circle, x = s.Square, y = s.Triangle,
        shoulder_left = s.L1, shoulder_right = s.R1,
        back = s.Share, start = s.Options, guide = s.PS,
        thumb_stick_left = s.L3, thumb_stick_right = s.R3,
        dpad_up = s.Dpad is DpadDirection.North or DpadDirection.Northeast or DpadDirection.Northwest,
        dpad_down = s.Dpad is DpadDirection.South or DpadDirection.Southeast or DpadDirection.Southwest,
        dpad_left = s.Dpad is DpadDirection.West or DpadDirection.Northwest or DpadDirection.Southwest,
        dpad_right = s.Dpad is DpadDirection.East or DpadDirection.Northeast or DpadDirection.Southeast,
        axis_left_x = ToAxis(s.LeftX), axis_left_y = ToAxis((byte)(255 - s.LeftY)),
        axis_right_x = ToAxis(s.RightX), axis_right_y = ToAxis((byte)(255 - s.RightY)),
        trigger_left = s.L2, trigger_right = s.R2
    };

    /// <summary>0..255 (128 centre) to the XInput -32768..32767 range.</summary>
    internal static short ToAxis(byte v) => (short)Math.Clamp((v - 128) * 256 + (v > 128 ? 255 : 0), short.MinValue, short.MaxValue);

    // ---- IMotionPad (DSU) ----
    public int DsuState => Dropped ? 0 : 2;
    public int DsuModel => 2;
    public int DsuConnection => IsBluetooth ? 2 : 1;
    public int DsuBattery => SonyReportParser.ToBatteryLevel(BatteryPercent);
    public int PacketCount { get { lock (_stateLock) return _packets; } }
    public ulong MotionTimestamp { get { lock (_stateLock) return _timestamp; } }

    /// <summary>
    /// UdpServer.ReportToBuffer writes accel as (Y, -Z, X) and gyro as (Y, Z, X) of these vectors (Joy-Con axes).
    /// The DSU protocol was designed around the DS4, so Sony axes must reach the packet unchanged; the vectors
    /// below are built so that the packet receives (accelX, accelY, accelZ) and (gyroX, gyroY, gyroZ) as-is.
    /// </summary>
    public Vector3 GetAccel()
    {
        lock (_stateLock)
        {
            float k = 1f / SonyReportParser.AccelCountsPerG;
            return new Vector3(_state.AccelZ * k, _state.AccelX * k, -_state.AccelY * k);
        }
    }

    public Vector3 GetGyro()
    {
        lock (_stateLock)
        {
            float k = 1f / SonyReportParser.GyroCountsPerDps;
            return new Vector3(_state.GyroZ * k, _state.GyroX * k, _state.GyroY * k);
        }
    }

    public OutputControllerDualShock4InputState GetDs4State()
    {
        lock (_stateLock)
        {
            SonyState s = _state;
            return new OutputControllerDualShock4InputState
            {
                cross = s.Cross, circle = s.Circle, square = s.Square, triangle = s.Triangle,
                shoulder_left = s.L1, shoulder_right = s.R1,
                trigger_left = s.L2Button, trigger_right = s.R2Button,
                share = s.Share, options = s.Options, ps = s.PS, touchpad = s.Touchpad,
                thumb_left = s.L3, thumb_right = s.R3, dPad = s.Dpad,
                thumb_left_x = s.LeftX, thumb_left_y = s.LeftY,
                thumb_right_x = s.RightX, thumb_right_y = s.RightY,
                trigger_left_value = s.L2, trigger_right_value = s.R2
            };
        }
    }

    private static PhysicalAddress ParseMac(string serial)
    {
        string hex = System.Text.RegularExpressions.Regex.Replace(serial ?? "", "[^0-9a-fA-F]", "");
        if (hex.Length != 12) return new PhysicalAddress(new byte[6]);
        var bytes = new byte[6];
        for (int i = 0; i < 6; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return new PhysicalAddress(bytes);
    }

    public void Dispose()
    {
        _running = false;
        _thread?.Join(ReadTimeoutMs * 3);
        lock (_hidLock)
        {
            if (_handle != IntPtr.Zero)
            {
                HIDapi.hid_close(_handle);
                _handle = IntPtr.Zero;
            }
        }
        _virtualXbox?.Disconnect();
        _virtualXbox = null;
    }
}
