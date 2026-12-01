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
/// Uses the controller's own IMU calibration, sets the light bar / player LEDs by slot, and forwards game rumble
/// from the virtual Xbox pad to the physical motors.
/// </summary>
public sealed class SonyController : IMotionPad, IDisposable
{
    private const int ReadTimeoutMs = 100;
    private const int ReportBufferSize = 128;
    private const int DropAfterFailures = 30; // ~3 s of failed reads
    private const ulong MicrosecondsPerReport = 4000;

    // Reads run on the poll thread without a lock (hidapi allows a concurrent write on Windows); _writeLock
    // serialises writes and guards closing the handle, so rumble is not delayed by the 100 ms read timeout.
    private readonly object _writeLock = new();
    private readonly object _stateLock = new();
    private SonyCalibration _calibration = SonyCalibration.Default;
    private readonly InactivityTracker _inactivity = new(DateTime.UtcNow);
    private int _inactivityMinutes = AppSettings.GetInt("PowerOffInactivity", -1);
    private int _lastButtonMask;
    private int _powerOffRequested;
    private SonyOutputState _output;
    private byte _outputSequence;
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

    /// <summary>True when the controller's own IMU calibration is in use (false = factory scale).</summary>
    public bool HasCalibration => !_calibration.IsDefault;

    public void Start(bool virtualXbox)
    {
        ReadCalibration();
        var (red, green, blue) = SonyOutputReport.PlayerColor(PadId + 1);
        _output = new SonyOutputState(0, 0, red, green, blue, PadId + 1);
        SendOutput();
        if (virtualXbox && Program.emClient != null)
        {
            try
            {
                _virtualXbox = new OutputControllerXbox360();
                _virtualXbox.FeedbackReceived += OnVirtualPadRumble;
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

    /// <summary>
    /// Reads the IMU calibration feature report. Over Bluetooth this read is also what switches the controller
    /// from the reduced report (no motion) to the full one.
    /// </summary>
    private void ReadCalibration()
    {
        var (id, length) = SonyCalibration.FeatureReport(Model, IsBluetooth);
        var buf = new byte[length];
        buf[0] = id;
        int read;
        lock (_writeLock)
        {
            if (_handle == IntPtr.Zero) return;
            read = HIDapi.hid_get_feature_report(_handle, buf, new UIntPtr((uint)buf.Length));
        }
        SonyCalibration cal = read > 0 ? SonyCalibration.Parse(Model, IsBluetooth, buf) : null;
        if (cal != null)
        {
            _calibration = cal;
            return;
        }
        AppLog.Warn("Sony", Loc.Pick($"{DisplayName}: calibração do giroscópio indisponível; a usar a escala de fábrica",
            $"{DisplayName}: gyro calibration unavailable; using the factory scale"), toUi: false);
    }

    /// <summary>Game rumble sent to the virtual Xbox pad goes to the physical motors (if the profile allows rumble).</summary>
    private void OnVirtualPadRumble(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360FeedbackReceivedEventArgs e)
    {
        bool allowed = ProfileManager.GetProfileFor(Serial)?.EnableRumble ?? true;
        SetRumble(allowed ? e.LargeMotor : (byte)0, allowed ? e.SmallMotor : (byte)0);
    }

    public void SetInactivityTimeout(int minutes) => _inactivityMinutes = minutes;

    /// <summary>
    /// Auto power-off: buttons and real stick movement count as activity. Only over Bluetooth: a USB controller
    /// is charging and cannot be turned off from the PC.
    /// </summary>
    private void TrackActivity(SonyState s)
    {
        DateTime now = DateTime.UtcNow;
        int mask = ButtonMask(s);
        if (mask != _lastButtonMask)
        {
            _lastButtonMask = mask;
            _inactivity.Touch(now);
            Interlocked.Exchange(ref _powerOffRequested, 0);
        }
        _inactivity.ObserveSticks(Axis(s.LeftX), Axis(s.LeftY), Axis(s.RightX), Axis(s.RightY), now);
        if (!IsBluetooth) return;

        switch (_inactivity.Evaluate(now, _inactivityMinutes))
        {
            case InactivityAction.Warn:
                Notifications.InactivityWarning(DisplayName, () => _inactivity.Touch(DateTime.UtcNow));
                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    SetRumble(180, 0);
                    await System.Threading.Tasks.Task.Delay(200);
                    SetRumble(0, 0);
                });
                break;
            case InactivityAction.PowerOff:
                if (Interlocked.Exchange(ref _powerOffRequested, 1) == 1) break;
                ulong address = MacToAddress(PadMacAddress);
                if (address == 0) break;
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    var (ok, msg) = BluetoothManager.DisconnectHid(address);
                    Program.mgr?.form?.AppendTextBox(ok
                        ? Loc.Pick($"{DisplayName} desligado por inatividade.\r\n", $"{DisplayName} powered off after inactivity.\r\n")
                        : $"{DisplayName}: {msg}\r\n");
                });
                break;
        }
    }

    private static float Axis(byte v) => (v - 128) / 128f;

    private static int ButtonMask(SonyState s)
    {
        bool[] b =
        {
            s.Square, s.Cross, s.Circle, s.Triangle, s.L1, s.R1, s.L2Button, s.R2Button,
            s.Share, s.Options, s.L3, s.R3, s.PS, s.Touchpad, s.Mute
        };
        int mask = (int)s.Dpad << 16;
        for (int i = 0; i < b.Length; i++) if (b[i]) mask |= 1 << i;
        return mask;
    }

    private static ulong MacToAddress(System.Net.NetworkInformation.PhysicalAddress mac)
    {
        byte[] bytes = mac?.GetAddressBytes();
        if (bytes == null || bytes.Length != 6) return 0;
        ulong address = 0;
        foreach (byte x in bytes) address = (address << 8) | x;
        return address;
    }

    /// <summary>Sets both motors (0..255). Sends only when the value changes.</summary>
    public void SetRumble(byte strong, byte weak)
    {
        lock (_writeLock)
        {
            if (_output.StrongMotor == strong && _output.WeakMotor == weak) return;
            _output = _output with { StrongMotor = strong, WeakMotor = weak };
        }
        SendOutput();
    }

    private void SendOutput()
    {
        lock (_writeLock)
        {
            if (_handle == IntPtr.Zero) return;
            byte[] report = SonyOutputReport.Build(Model, IsBluetooth, _outputSequence++, _output);
            if (HIDapi.hid_write(_handle, report, new UIntPtr((uint)report.Length)) < 0)
            {
                AppLog.Warn("Sony", $"{DisplayName}: output report (rumble/lights) failed", toUi: false);
            }
        }
    }

    private void PollLoop()
    {
        var buf = new byte[ReportBufferSize];
        int failures = 0;
        IntPtr handle = _handle;
        while (_running && handle != IntPtr.Zero)
        {
            int read = HIDapi.hid_read_timeout(handle, buf, new UIntPtr((uint)buf.Length), ReadTimeoutMs);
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

        TrackActivity(s);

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
            float x = _calibration.AccelG(0, _state.AccelX);
            float y = _calibration.AccelG(1, _state.AccelY);
            float z = _calibration.AccelG(2, _state.AccelZ);
            return new Vector3(z, x, -y);
        }
    }

    public Vector3 GetGyro()
    {
        lock (_stateLock)
        {
            float pitch = _calibration.GyroDps(0, _state.GyroX);
            float yaw = _calibration.GyroDps(1, _state.GyroY);
            float roll = _calibration.GyroDps(2, _state.GyroZ);
            return new Vector3(roll, pitch, yaw);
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
        SetRumble(0, 0); // never leave the motors running
        lock (_writeLock)
        {
            if (_handle != IntPtr.Zero)
            {
                HIDapi.hid_close(_handle);
                _handle = IntPtr.Zero;
            }
        }
        if (_virtualXbox != null) _virtualXbox.FeedbackReceived -= OnVirtualPadRumble;
        _virtualXbox?.Disconnect();
        _virtualXbox = null;
    }
}
