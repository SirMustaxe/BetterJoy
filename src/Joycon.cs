using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Threading;
using System.Windows.Forms;
using BetterJoyForCemu.Controller;
using BetterJoyForCemu.Properties;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using WindowsInput;
using WindowsInput.Events;

namespace BetterJoyForCemu;

public sealed class JoyconTelemetry
{
    public string DisplayName { get; init; } = "";
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public string Transport { get; init; } = "USB";
    public string SerialNumber { get; init; } = "";
    public string MacAddress { get; init; } = "";
    public string FirmwareVersion { get; init; } = "";
    public Color BodyColor { get; init; } = Color.Empty;
    public Color ButtonsColor { get; init; } = Color.Empty;
    public int BatteryPercent { get; init; }
    public int BatteryRaw { get; init; }
    public bool IsCharging { get; init; }
    public int PacketCounter { get; init; }
    public int PacketRateHz { get; init; }
    public string StateName { get; init; } = "";
    public ushort[] RawStickLeft { get; init; } = new ushort[2];
    public ushort[] RawStickRight { get; init; } = new ushort[2];
    public float[] StickLeft { get; init; } = new float[2];
    public float[] StickRight { get; init; } = new float[2];
    public ushort[] StickCalLeft { get; init; } = new ushort[6];
    public ushort[] StickCalRight { get; init; } = new ushort[6];
    public ushort DeadzoneLeft { get; init; }
    public ushort DeadzoneRight { get; init; }
    public bool[] Buttons { get; init; } = new bool[20];
    public Vector3 Accel { get; init; }
    public Vector3 Gyro { get; init; }
    public bool IsThirdParty { get; init; }
    public string ActiveProfileName { get; init; } = "";
    public string VirtualOutputType { get; init; } = "";
}

public class Joycon
{
    public enum DebugType
    {
        NONE,
        ALL,
        COMMS,
        THREADING,
        IMU,
        RUMBLE,
        SHAKE
    }

    public enum state_ : uint
    {
        NOT_ATTACHED,
        DROPPED,
        NO_JOYCONS,
        ATTACHED,
        INPUT_MODE_0x30,
        IMU_DATA_OK
    }

    public enum Button
    {
        DPAD_DOWN,
        DPAD_RIGHT,
        DPAD_LEFT,
        DPAD_UP,
        SL,
        SR,
        MINUS,
        HOME,
        PLUS,
        CAPTURE,
        STICK,
        SHOULDER_1,
        SHOULDER_2,
        B,
        A,
        Y,
        X,
        STICK2,
        SHOULDER2_1,
        SHOULDER2_2
    }

    private sealed class Rumble
    {
        private readonly object _queueLock = new();
        private readonly Queue<float[]> _queue = new();

        public Rumble(float[] rumbleInfo)
        {
            _queue.Enqueue(rumbleInfo);
        }

        public bool HasPending
        {
            get
            {
                lock (_queueLock) return _queue.Count > 0;
            }
        }

        public void SetVals(float lowFreq, float highFreq, float amplitude)
        {
            float[] item = { lowFreq, highFreq, amplitude };
            lock (_queueLock)
            {
                if (_queue.Count > 15) _queue.Dequeue();
                _queue.Enqueue(item);
            }
        }

        private static float Clamp(float x, float min, float max) => x < min ? min : (x > max ? max : x);

        private static byte EncodeAmp(float amp)
        {
            if (amp <= 0f) return 0;
            if (amp < 0.117f) return (byte)((Math.Log(amp * 1000f, 2.0) * 32.0 - 96.0) / (5.0 - Math.Pow(amp, 2.0)) - 1.0);
            if (amp < 0.23f) return (byte)(Math.Log(amp * 1000f, 2.0) * 32.0 - 96.0 - 92.0);
            return (byte)((Math.Log(amp * 1000f, 2.0) * 32.0 - 96.0) * 2.0 - 246.0);
        }

        public byte[] GetData()
        {
            float[] vals;
            lock (_queueLock)
            {
                if (_queue.Count == 0) return new byte[] { 0, 1, 64, 64, 0, 1, 64, 64 };
                vals = _queue.Dequeue();
            }

            byte[] buf = new byte[8];
            if (vals[2] <= 0f)
            {
                buf[0] = 0; buf[1] = 1; buf[2] = 64; buf[3] = 64;
            }
            else
            {
                float lf = Clamp(vals[0], 40.875885f, 626.28613f);
                float hf = Clamp(vals[1], 81.75177f, 1252.5723f);
                float amp = Clamp(vals[2], 0f, 1f);

                ushort encodedHf = (ushort)((Math.Round(32.0 * Math.Log(hf * 0.1f, 2.0)) - 96.0) * 4.0);
                byte encodedLf = (byte)(Math.Round(32.0 * Math.Log(lf * 0.1f, 2.0)) - 64.0);
                byte encodedAmp = EncodeAmp(amp);

                ushort hfAmp = (ushort)(Math.Round((double)encodedAmp) * 0.5);
                byte hfOdd = (byte)(hfAmp % 2);
                if (hfOdd > 0) hfAmp--;
                hfAmp >>= 1;
                hfAmp += 64;
                if (hfOdd > 0) hfAmp |= 0x8000;

                encodedAmp = (byte)(encodedAmp - encodedAmp % 2);
                buf[0] = (byte)(encodedHf & 0xFF);
                buf[1] = (byte)(((encodedHf >> 8) & 0xFF) + encodedAmp);
                buf[2] = (byte)(((hfAmp >> 8) & 0xFF) + encodedLf);
                buf[3] = (byte)(hfAmp & 0xFF);
            }

            for (int i = 0; i < 4; i++) buf[4 + i] = buf[i];
            return buf;
        }
    }

    public string path = string.Empty;
    public bool isPro;
    public bool isSnes;
    private readonly bool isUSB;
    private readonly bool isBluetooth;
    private Joycon _other;
    public bool active_gyro;
    private long inactivity = Stopwatch.GetTimestamp();
    public bool send = true;
    public DebugType debug_type = (DebugType)AppSettings.GetInt("DebugType", 0);
    public bool isLeft;
    public volatile state_ state;

    private readonly bool[] buttons_down = new bool[20];
    private readonly bool[] buttons_up = new bool[20];
    private bool[] buttons = new bool[20];
    private readonly bool[] down_ = new bool[20];
    private readonly long[] buttons_down_timestamp = new long[20];
    private float[] stick = new float[2];
    private float[] stick2 = new float[2];

    private IntPtr handle;
    private readonly object _hidLock = new();
    private readonly byte[] default_buf = { 0, 1, 64, 64, 0, 1, 64, 64 };
    private readonly byte[] stick_raw = new byte[3];
    private readonly ushort[] stick_cal = new ushort[6];
    private ushort deadzone;
    private readonly ushort[] stick_precal = new ushort[2];
    private readonly byte[] stick2_raw = new byte[3];
    private readonly ushort[] stick2_cal = new ushort[6];
    private ushort deadzone2;
    private readonly ushort[] stick2_precal = new ushort[2];

    private volatile bool stop_polling = true;
    private readonly bool imu_enabled;
    private readonly short[] acc_r = new short[3];
    private readonly short[] acc_neutral = new short[3];
    private readonly short[] acc_sensiti = new short[3];
    private Vector3 acc_g;
    private readonly short[] gyr_r = new short[3];
    private readonly short[] gyr_neutral = new short[3];
    private readonly short[] gyr_sensiti = new short[3];
    private Vector3 gyr_g;
    private float[] cur_rotation;

    private readonly short[] acc_sen = { 16384, 16384, 16384 };
    private readonly short[] gyr_sen = { 18642, 18642, 18642 };
    private readonly short[] pro_hor_offset = { -710, 0, 0 };
    private readonly short[] left_hor_offset = new short[3];
    private readonly short[] right_hor_offset = new short[3];

    private bool do_localize;
    private float filterweight;
    private const uint report_len = 49u;
    private readonly Rumble rumble_obj;
    private byte global_count;

    public int PadId;
    public int battery = -1;
    public bool IsCharging { get; private set; }
    public int model = 2;
    public int constate = 2;
    public int connection = 3;
    public PhysicalAddress PadMacAddress = new(new byte[] { 1, 2, 3, 4, 5, 6 });
    public ulong Timestamp;
    public int packetCounter;
    public string FirmwareVersion { get; private set; } = string.Empty;

    public OutputControllerXbox360 out_xbox;
    public OutputControllerDualShock4 out_ds4;
    private readonly object _outputLock = new();

    private int lowFreq = AppSettings.GetInt("LowFreqRumble", 40);
    private int highFreq = AppSettings.GetInt("HighFreqRumble", 120);
    private bool toRumble = AppSettings.GetBool("EnableRumble", true);
    private bool showAsXInput = AppSettings.GetBool("ShowAsXInput", true);
    private bool showAsDS4 = AppSettings.GetBool("ShowAsDS4", false);

    public MainForm form;
    public string serial_number;
    private readonly bool thirdParty;
    private float[] activeData;
    private bool _useCustomImuBias;
    public ushort VendorId { get; set; } = 0x057E;
    public ushort ProductId { get; set; } = 0x2009;
    public Color BodyColor { get; private set; } = Color.Empty;
    public Color ButtonsColor { get; private set; } = Color.Empty;
    public string ActiveProfileName { get; private set; } = "Default";
    private readonly Stopwatch _rateWatch = Stopwatch.StartNew();
    private int _rateFrames;
    public int PacketRateHz { get; private set; }

    private static readonly float AHRS_beta = AppSettings.GetFloat("AHRS_beta", 0.05f);
    private readonly MadgwickAHRS AHRS = new(0.005f, AHRS_beta);
    private byte ts_en;
    private bool ts_initialized;

    private readonly Stopwatch shakeTimer = Stopwatch.StartNew();
    private long shakedTime;
    private bool hasShaked;
    private readonly bool dragToggle = AppSettings.GetBool("DragToggle", false);
    private readonly Dictionary<int, bool> mouse_toggle_btn = new();

    private readonly bool HomeLongPowerOff = AppSettings.GetBool("HomeLongPowerOff", true);
    private long PowerOffInactivityMins = AppSettings.GetInt("PowerOffInactivity", -1);
    private readonly bool ChangeOrientationDoubleClick = AppSettings.GetBool("ChangeOrientationDoubleClick", true);
    private long lastDoubleClick = -1L;

    // Capture/Home actions come from this controller's effective profile (global or pinned per controller).
    private string captureMapping = Config.Value("capture");
    private string homeMapping = Config.Value("home");

    // Capture + Minus cycles profiles. When enabled, the Capture action fires on release (only if no combo
    // happened while it was held) so switching profile does not also take a screenshot.
    private readonly bool ProfileSwitchCombo = AppSettings.GetBool("ProfileSwitchCombo", true);
    private bool captureComboUsed;
    private const int ProfileSwitchRumbleMs = 120;

    private string extraGyroFeature = AppSettings.GetString("GyroToJoyOrMouse", "false");
    private readonly bool UseFilteredIMU = AppSettings.GetBool("UseFilteredIMU", true);
    private readonly int GyroMouseSensitivityX = AppSettings.GetInt("GyroMouseSensitivityX", 1200);
    private readonly int GyroMouseSensitivityY = AppSettings.GetInt("GyroMouseSensitivityY", 800);
    private readonly float GyroStickSensitivityX = AppSettings.GetFloat("GyroStickSensitivityX", 40.0f);
    private readonly float GyroStickSensitivityY = AppSettings.GetFloat("GyroStickSensitivityY", 10.0f);
    private readonly float GyroStickReduction = AppSettings.GetFloat("GyroStickReduction", 1.5f);
    private bool GyroHoldToggle = AppSettings.GetBool("GyroHoldToggle", true);
    private bool GyroAnalogSliders = AppSettings.GetBool("GyroAnalogSliders", false);
    private readonly int GyroAnalogSensitivity = AppSettings.GetInt("GyroAnalogSensitivity", 400);
    private readonly bool AutoSwitchBluetoothMode = AppSettings.GetBool("AutoSwitchBluetoothMode", true);
    private readonly int BluetoothKeepAliveMs = Math.Max(500, AppSettings.GetInt("BluetoothKeepAliveMs", 1500));
    private readonly int BluetoothDropTimeoutMs = Math.Max(2000, AppSettings.GetInt("BluetoothDropTimeoutMs", 6000));

    private readonly byte[] sliderVal = new byte[2];
    private Thread PollThreadObj;
    public float[] otherStick = new float[2];
    private bool swapAB = AppSettings.GetBool("SwapAB", false);
    private bool swapXY = AppSettings.GetBool("SwapXY", false);
    private bool lowBatteryNotified;

    public bool IsUSB => isUSB;
    public bool IsBluetooth => isBluetooth;
    public bool IsThirdParty => thirdParty;
    public int BatteryPercent => battery switch { 4 => 100, 3 => 75, 2 => 50, 1 => 25, _ => 0 };
    public string DisplayName => isSnes ? "SNES Controller" : (isPro ? "Pro Controller" : (isLeft ? "Joy-Con (L)" : "Joy-Con (R)"));

    public Joycon other
    {
        get => _other;
        set
        {
            _other = value;
            if (_other == null || _other == this)
            {
                SetLEDByPlayerNum(PadId);
                return;
            }
            int num = Math.Min(_other.PadId, PadId);
            SetLEDByPlayerNum(num);
        }
    }

    public byte LED { get; private set; }

    public Joycon(IntPtr handle_, bool imu, bool localize, float alpha, bool left, string path, string serialNum, int id = 0, bool isPro = false, bool isSnes = false, bool thirdParty = false)
    {
        serial_number = serialNum ?? string.Empty;
        activeData = new float[6];
        handle = handle_;
        imu_enabled = imu;
        do_localize = localize;
        rumble_obj = new Rumble(new float[] { lowFreq, highFreq, 0f });
        for (int i = 0; i < buttons_down_timestamp.Length; i++) buttons_down_timestamp[i] = -1L;

        filterweight = alpha;
        isLeft = left;
        PadId = id;
        LED = (byte)(1 << Math.Min(3, PadId));
        this.isPro = isPro || isSnes;
        this.isSnes = isSnes;

        isBluetooth = HIDapi.IsBluetoothPath(path);
        isUSB = !isBluetooth && (serial_number == "000000000001" || path.Contains("vid_", StringComparison.OrdinalIgnoreCase));

        this.thirdParty = thirdParty;
        this.path = path;
        connection = isUSB ? 1 : 2;

        if (showAsXInput && Program.emClient != null)
        {
            out_xbox = new OutputControllerXbox360();
            if (toRumble) out_xbox.FeedbackReceived += ReceiveRumble;
        }
        if (showAsDS4 && Program.emClient != null)
        {
            out_ds4 = new OutputControllerDualShock4();
            if (toRumble) out_ds4.FeedbackReceived += Ds4_FeedbackReceived;
        }
    }

    public void SetLEDByPlayerNum(int id)
    {
        if (id > 3) id = 3;
        if (id < 0) id = 0;
        if (AppSettings.GetBool("UseIncrementalLights", true))
        {
            int i = id;
            LED = 0;
            do { LED |= (byte)(1 << i); } while (--i >= 0);
        }
        else
        {
            LED = (byte)(1 << id);
        }
        SetPlayerLED(LED);
    }

    public void getActiveData()
    {
        if (form != null)
        {
            activeData = form.activeCaliData(serial_number);
        }
    }

    public void RecenterGyro()
    {
        AHRS.Reset();
    }

    public void ReceiveRumble(Xbox360FeedbackReceivedEventArgs e)
    {
        DebugPrint("Rumble data received: XInput", DebugType.RUMBLE);
        float amp = Math.Max(e.LargeMotor, e.SmallMotor) / 255f;
        SetRumble(lowFreq, highFreq, amp);
        if (other != null && other != this) other.SetRumble(lowFreq, highFreq, amp);
    }

    public void Ds4_FeedbackReceived(DualShock4FeedbackReceivedEventArgs e)
    {
        DebugPrint("Rumble data received: DS4", DebugType.RUMBLE);
        float amp = Math.Max(e.LargeMotor, e.SmallMotor) / 255f;
        SetRumble(lowFreq, highFreq, amp);
        if (other != null && other != this) other.SetRumble(lowFreq, highFreq, amp);
    }

    public void DebugPrint(string s, DebugType d)
    {
        if (debug_type != DebugType.NONE && (d == DebugType.ALL || d == debug_type || debug_type == DebugType.ALL))
        {
            form?.AppendTextBox(s + "\r\n");
        }
    }

    public bool GetButtonDown(Button b) => buttons_down[(int)b];
    public bool GetButton(Button b) => buttons[(int)b];
    public bool GetButtonUp(Button b) => buttons_up[(int)b];
    public float[] GetStick() => stick;
    public float[] GetStick2() => stick2;
    public Vector3 GetGyro() => gyr_g;
    public Vector3 GetAccel() => acc_g;

    public int Attach()
    {
        state = state_.ATTACHED;
        lock (_hidLock)
        {
            HIDapi.hid_set_nonblocking(handle, 0);

            if (isUSB)
            {
                byte[] buf = new byte[64];
                form?.AppendTextBox("Using USB connection.\r\n");
                if (!SendUsbCmdAndWaitAck(buf, 0x01))
                {
                    // Controller may still be in 0x80 0x04 streaming mode from a prior session: stop streaming and retry once.
                    Array.Clear(buf, 0, buf.Length);
                    buf[0] = 0x80; buf[1] = 0x05;
                    HIDapi.hid_write(handle, buf, new UIntPtr(2u));
                    Thread.Sleep(30);
                    while (HIDapi.hid_read_timeout(handle, buf, new UIntPtr(64u), 10) > 0) { }
                    SendUsbCmdAndWaitAck(buf, 0x01);
                }

                if (buf[0] != 0x81 && !thirdParty)
                {
                    form?.AppendTextBox("Resetting USB connection...\r\n");
                    SubcommandUnsafe(0x06, new byte[] { 0x01 }, 1u);
                    throw new Exception("reset_usb");
                }

                if (buf[0] == 0x81)
                {
                    if (buf[3] == 0x03)
                    {
                        PadMacAddress = new PhysicalAddress(new byte[] { buf[9], buf[8], buf[7], buf[6], buf[5], buf[4] });
                    }

                    foreach (byte cmd in new byte[] { 0x02, 0x03, 0x02, 0x04 })
                    {
                        Array.Clear(buf, 0, buf.Length);
                        buf[0] = 0x80; buf[1] = cmd;
                        HIDapi.hid_write(handle, buf, new UIntPtr(2u));
                        HIDapi.hid_read_timeout(handle, buf, new UIntPtr(64u), 100);
                    }
                }

                // Query DeviceInfo (0x02) for firmware version on USB too
                if (TrySubcommandUnsafe(0x02, Array.Empty<byte>(), 0u, out byte[] usbDevRsp, print: false) && usbDevRsp.Length >= 25)
                {
                    FirmwareVersion = $"{usbDevRsp[15]}.{usbDevRsp[16]:D2}";
                }
            }
            else
            {
                form?.AppendTextBox("Using Bluetooth connection.\r\n");
                // Request device info (firmware & real MAC address) over Bluetooth
                if (TrySubcommandUnsafe(0x02, Array.Empty<byte>(), 0u, out byte[] devRsp, print: false) && devRsp.Length >= 25)
                {
                    FirmwareVersion = $"{devRsp[15]}.{devRsp[16]:D2}";
                    byte[] mac = { devRsp[19], devRsp[20], devRsp[21], devRsp[22], devRsp[23], devRsp[24] };
                    if (mac.Any(b => b != 0))
                    {
                        PadMacAddress = new PhysicalAddress(mac);
                        if (string.IsNullOrWhiteSpace(serial_number))
                        {
                            serial_number = string.Concat(mac.Select(b => b.ToString("x2")));
                        }
                    }
                }
            }

            dump_calibration_data_unsafe();
            BlinkHomeLightUnsafe();
            SetPlayerLEDUnsafe(LED);
            TrySubcommandUnsafe(0x40, new byte[] { (byte)(imu_enabled ? 1 : 0) }, 1u, out _);
            TrySubcommandUnsafe(0x48, new byte[] { 0x01 }, 1u, out _);
            if (!TrySubcommandUnsafe(0x03, new byte[] { 0x30 }, 1u, out _) && !isUSB)
            {
                Thread.Sleep(30);
                TrySubcommandUnsafe(0x03, new byte[] { 0x30 }, 1u, out _);
            }

            DebugPrint("Done with init.", DebugType.COMMS);
            HIDapi.hid_set_nonblocking(handle, 1);
        }
        return 0;
    }

    private bool SendUsbCmdAndWaitAck(byte[] buf, byte cmd)
    {
        Array.Clear(buf, 0, buf.Length);
        buf[0] = 0x80;
        buf[1] = cmd;
        HIDapi.hid_write(handle, buf, new UIntPtr(2u));
        for (int t = 0; t < 5; t++)
        {
            Array.Clear(buf, 0, buf.Length);
            int r = HIDapi.hid_read_timeout(handle, buf, new UIntPtr(64u), 80);
            if (r > 0 && buf[0] == 0x81) return true;
        }
        return false;
    }

    public void SetPlayerLED(byte leds = 0)
    {
        if (handle == IntPtr.Zero || state <= state_.DROPPED) return;
        lock (_hidLock)
        {
            SetPlayerLEDUnsafe(leds);
        }
    }

    private void SetPlayerLEDUnsafe(byte leds)
    {
        SubcommandUnsafe(0x30, new byte[] { leds }, 1u);
    }

    public void BlinkHomeLight()
    {
        if (handle == IntPtr.Zero || thirdParty || state <= state_.DROPPED) return;
        lock (_hidLock)
        {
            BlinkHomeLightUnsafe();
        }
    }

    private void BlinkHomeLightUnsafe()
    {
        if (thirdParty) return;
        byte[] data = Enumerable.Repeat((byte)0xFF, 25).ToArray();
        data[0] = 0x18;
        data[1] = 0x01;
        SubcommandUnsafe(0x38, data, 25u);
    }

    public void SetHomeLight(bool on)
    {
        if (handle == IntPtr.Zero || thirdParty || state <= state_.DROPPED) return;
        lock (_hidLock)
        {
            byte[] data = Enumerable.Repeat((byte)0xFF, 25).ToArray();
            if (on)
            {
                data[0] = 0x1F;
                data[1] = 0xF0;
            }
            else
            {
                data[0] = 0x10;
                data[1] = 0x01;
            }
            SubcommandUnsafe(0x38, data, 25u);
        }
    }

    public void PowerOff()
    {
        if (state <= state_.DROPPED || handle == IntPtr.Zero) return;
        stop_polling = true;
        lock (_outputLock)
        {
            out_xbox?.Disconnect();
            out_ds4?.Disconnect();
        }
        lock (_hidLock)
        {
            if (handle != IntPtr.Zero)
            {
                HIDapi.hid_set_nonblocking(handle, 0);
                SetPlayerLEDUnsafe(0);
                Thread.Sleep(20);
                SubcommandUnsafe(0x06, new byte[] { 0x00 }, 1u);
            }
            state = state_.DROPPED;
        }
        form?.AppendTextBox($"Powered off {DisplayName} to save battery.\r\n");
    }

    // Virtual-pad updates run ~120 times per second: log the first failure per controller, not every report.
    private bool _outputErrorReported;

    private void ReportOutputError(string target, Exception ex)
    {
        if (_outputErrorReported) return;
        _outputErrorReported = true;
        AppLog.Warn("ViGEm", $"{DisplayName}: falha a enviar input para o comando virtual {target} (ViGEmBus)", ex);
    }

    public void SetInactivityTimeout(int minutes)
    {
        PowerOffInactivityMins = minutes;
    }

    // Guards every field ApplyProfile writes; see ReceiveRaw.
    private readonly object _profileLock = new();

    public void ApplyProfile(ControllerProfile profile)
    {
        if (profile == null) return;
        lock (_profileLock)
        {
            ApplyProfileLocked(profile);
        }
    }

    private void ApplyProfileLocked(ControllerProfile profile)
    {
        ActiveProfileName = profile.Name;
        swapAB = profile.SwapAB;
        swapXY = profile.SwapXY;
        toRumble = profile.EnableRumble;
        lowFreq = profile.LowFreqRumble;
        highFreq = profile.HighFreqRumble;
        extraGyroFeature = profile.GyroToJoyOrMouse ?? "false";
        GyroHoldToggle = profile.GyroHoldToggle;
        GyroAnalogSliders = profile.GyroAnalogSliders;
        captureMapping = string.IsNullOrWhiteSpace(profile.CaptureMapping) ? "key_44" : profile.CaptureMapping;
        homeMapping = string.IsNullOrWhiteSpace(profile.HomeMapping) ? "0" : profile.HomeMapping;
        showAsXInput = profile.OutputMode == VirtualOutputMode.Xbox360;
        showAsDS4 = profile.OutputMode == VirtualOutputMode.DualShock4;

        if (profile.DeadzoneOverride >= 0)
        {
            deadzone = (ushort)profile.DeadzoneOverride;
            deadzone2 = (ushort)profile.DeadzoneOverride;
        }

        // Only primary/standalone controllers own ViGEm output devices
        bool ownsOutput = isPro || other == null || other == this || (other != null && other.PadId > PadId);
        if (!ownsOutput || Program.emClient == null || state <= state_.DROPPED) return;

        lock (_outputLock)
        {
            if (showAsXInput)
            {
                out_ds4?.Disconnect();
                out_ds4 = null;
                if (out_xbox == null)
                {
                    out_xbox = new OutputControllerXbox360();
                    if (toRumble) out_xbox.FeedbackReceived += ReceiveRumble;
                    if (state >= state_.ATTACHED) out_xbox.Connect();
                }
            }
            else if (showAsDS4)
            {
                out_xbox?.Disconnect();
                out_xbox = null;
                if (out_ds4 == null)
                {
                    out_ds4 = new OutputControllerDualShock4();
                    if (toRumble) out_ds4.FeedbackReceived += Ds4_FeedbackReceived;
                    if (state >= state_.ATTACHED) out_ds4.Connect();
                }
            }
            else
            {
                out_xbox?.Disconnect(); out_xbox = null;
                out_ds4?.Disconnect(); out_ds4 = null;
            }
        }
        form?.UpdateControllerCard(this);
    }

    public void ApplyCalibration(ControllerCalibration cal)
    {
        if (cal == null) return;
        if (cal.HasStickLeft && cal.StickLeftCal?.Length == 6)
        {
            Array.Copy(cal.StickLeftCal, stick_cal, 6);
        }
        deadzone = cal.DeadzoneLeft;
        if (cal.HasStickRight && cal.StickRightCal?.Length == 6)
        {
            Array.Copy(cal.StickRightCal, stick2_cal, 6);
        }
        deadzone2 = cal.DeadzoneRight;
        if (cal.HasImuBias && cal.ImuBias?.Length == 6)
        {
            activeData = (float[])cal.ImuBias.Clone();
            _useCustomImuBias = true;
        }
    }

    public void ResetCalibrationToFactory()
    {
        _useCustomImuBias = false;
        ProfileManager.DeleteCalibration(serial_number);
        if (handle != IntPtr.Zero && state > state_.DROPPED)
        {
            lock (_hidLock)
            {
                dump_calibration_data_unsafe();
            }
        }
    }

    public ushort[] GetRawStickPrecal(bool rightStick) => rightStick ? (ushort[])stick2_precal.Clone() : (ushort[])stick_precal.Clone();

    public (short[] AccelRaw, short[] GyroRaw) GetRawImu() => ((short[])acc_r.Clone(), (short[])gyr_r.Clone());

    public JoyconTelemetry GetTelemetry()
    {
        bool[] btnCopy = new bool[20];
        lock (buttons)
        {
            Array.Copy(buttons, btnCopy, 20);
        }
        string outType = out_xbox != null ? "Xbox 360 (XInput)" : (out_ds4 != null ? "DualShock 4 (PS4/PS5)" : "UDP Motion Only");
        return new JoyconTelemetry
        {
            DisplayName = DisplayName,
            VendorId = VendorId,
            ProductId = ProductId,
            Transport = isBluetooth ? "Bluetooth" : "USB",
            SerialNumber = serial_number,
            MacAddress = PadMacAddress?.ToString() ?? "",
            FirmwareVersion = FirmwareVersion,
            BodyColor = BodyColor,
            ButtonsColor = ButtonsColor,
            BatteryPercent = BatteryPercent,
            BatteryRaw = battery,
            IsCharging = IsCharging,
            PacketCounter = packetCounter,
            PacketRateHz = PacketRateHz,
            StateName = state.ToString(),
            RawStickLeft = (ushort[])stick_precal.Clone(),
            RawStickRight = (ushort[])stick2_precal.Clone(),
            StickLeft = (float[])stick.Clone(),
            StickRight = (float[])stick2.Clone(),
            StickCalLeft = (ushort[])stick_cal.Clone(),
            StickCalRight = (ushort[])stick2_cal.Clone(),
            DeadzoneLeft = deadzone,
            DeadzoneRight = deadzone2,
            Buttons = btnCopy,
            Accel = acc_g,
            Gyro = gyr_g,
            IsThirdParty = thirdParty,
            ActiveProfileName = ActiveProfileName,
            VirtualOutputType = outType
        };
    }

    private void BatteryChanged()
    {
        form?.UpdateControllerCard(this);
        if (battery <= 1 && !IsCharging && !lowBatteryNotified)
        {
            lowBatteryNotified = true;
            if (form != null && !form.IsDisposed)
            {
                form.ShowLowBatteryToast(this);
            }
        }
        else if (battery >= 2 || IsCharging)
        {
            lowBatteryNotified = false;
        }
    }

    public void SetFilterCoeff(float a) => filterweight = a;

    public void Detach(bool close = false)
    {
        stop_polling = true;
        out_xbox?.Disconnect();
        out_ds4?.Disconnect();

        lock (_hidLock)
        {
            if (handle != IntPtr.Zero)
            {
                if (state > state_.NO_JOYCONS && isUSB)
                {
                    HIDapi.hid_set_nonblocking(handle, 0);
                    byte[] buf = new byte[64];
                    buf[0] = 0x80; buf[1] = 0x05;
                    HIDapi.hid_write(handle, buf, new UIntPtr(2u));
                    buf[0] = 0x80; buf[1] = 0x06;
                    HIDapi.hid_write(handle, buf, new UIntPtr(2u));
                }
                if (close || state > state_.DROPPED)
                {
                    HIDapi.hid_close(handle);
                    handle = IntPtr.Zero;
                }
            }
        }
        state = state_.NOT_ATTACHED;
    }

    private int ReceiveRaw()
    {
        if (handle == IntPtr.Zero) return -2;

        byte[] report = new byte[report_len];
        int bytesRead;
        lock (_hidLock)
        {
            if (handle == IntPtr.Zero) return -2;
            bytesRead = HIDapi.hid_read_timeout(handle, report, new UIntPtr(report_len), 5);
        }

        if (bytesRead <= 0)
        {
            return bytesRead;
        }

        // Profile changes (UI thread) and report processing (this poll thread) are serialized, so a report
        // never runs with half of one profile's settings and half of another's.
        lock (_profileLock)
        {
            return ProcessReportLocked(report, bytesRead);
        }
    }

    private int ProcessReportLocked(byte[] report, int bytesRead)
    {
        byte reportId = report[0];
        if (reportId == 0x00)
        {
            // Ignore empty/idle reports safely instead of crashing the poll thread.
            return bytesRead;
        }

        if (reportId == 0x3F)
        {
            ProcessSimpleHidReport(report);
            return bytesRead;
        }

        bool hasImu = reportId is 0x30 or 0x31;
        int samples = hasImu ? 3 : 1;

        for (int i = 0; i < samples; i++)
        {
            if (hasImu)
            {
                ExtractIMUValues(report, i);
            }

            if (i == 0)
            {
                int rawDelta = ts_initialized ? ((report[1] - ts_en) & 0xFF) : 3;
                int b = Math.Max(0, rawDelta - 3);
                Timestamp += (ulong)(b * 5000L);

                ProcessButtonsAndStick(report);
                DoThingsWithButtons();

                int prevBatt = battery;
                bool prevCharging = IsCharging;
                byte battNibble = (byte)((report[2] & 0xF0) >> 4);
                IsCharging = (battNibble & 0x01) != 0;
                battery = Math.Clamp(battNibble >> 1, 0, 4);
                if (prevBatt != battery || prevCharging != IsCharging)
                {
                    BatteryChanged();
                }
            }

            Timestamp += 5000uL;
            packetCounter++;
            _rateFrames++;
            if (_rateWatch.ElapsedMilliseconds >= 1000)
            {
                PacketRateHz = (int)Math.Round(_rateFrames * 1000.0 / _rateWatch.ElapsedMilliseconds);
                _rateFrames = 0;
                _rateWatch.Restart();
            }
            Program.server?.NewReportIncoming(this);

            lock (_outputLock)
            {
                if (out_ds4 != null)
                {
                    try { out_ds4.UpdateInput(MapToDualShock4Input(this)); } catch (Exception ex) { ReportOutputError("DS4", ex); }
                }
            }
        }

        lock (_outputLock)
        {
            if (out_xbox != null)
            {
                try { out_xbox.UpdateInput(MapToXbox360Input(this)); } catch (Exception ex) { ReportOutputError("Xbox 360", ex); }
            }
        }

        if (ts_initialized && ts_en == report[1] && !isSnes)
        {
            DebugPrint($"Duplicate timestamp enqueued. TS: {ts_en:X2}", DebugType.THREADING);
        }
        ts_en = report[1];
        ts_initialized = true;
        DebugPrint($"Enqueue. Bytes read: {bytesRead:D}. Report: 0x{reportId:X2}, TS: {report[1]:X2}", DebugType.THREADING);
        return bytesRead;
    }

    private void ProcessSimpleHidReport(byte[] report)
    {
        // Report 0x3F can appear right after Bluetooth connect/wake before 0x30 takes effect.
        lock (buttons)
        {
            Array.Copy(buttons, down_, buttons.Length);
            buttons = new bool[20];
            if (isPro)
            {
                buttons[13] = (report[1] & 0x01) != 0; // B
                buttons[14] = (report[1] & 0x02) != 0; // A
                buttons[15] = (report[1] & 0x04) != 0; // Y
                buttons[16] = (report[1] & 0x08) != 0; // X
                buttons[11] = (report[1] & 0x10) != 0; // L
                buttons[18] = (report[1] & 0x20) != 0; // R
                buttons[12] = (report[1] & 0x40) != 0; // ZL
                buttons[19] = (report[1] & 0x80) != 0; // ZR
                buttons[6] = (report[2] & 0x01) != 0;  // Minus
                buttons[8] = (report[2] & 0x02) != 0;  // Plus
                buttons[10] = (report[2] & 0x04) != 0; // LStick
                buttons[17] = (report[2] & 0x08) != 0; // RStick
                buttons[7] = (report[2] & 0x10) != 0;  // Home
                buttons[9] = (report[2] & 0x20) != 0;  // Capture

                byte hat = report[3];
                buttons[3] = hat is 0 or 1 or 7; // Up
                buttons[1] = hat is 1 or 2 or 3; // Right
                buttons[0] = hat is 3 or 4 or 5; // Down
                buttons[2] = hat is 5 or 6 or 7; // Left
            }
            UpdateButtonEdges();
        }

        if (out_ds4 != null) { try { out_ds4.UpdateInput(MapToDualShock4Input(this)); } catch (Exception ex) { ReportOutputError("DS4", ex); } }
        if (out_xbox != null) { try { out_xbox.UpdateInput(MapToXbox360Input(this)); } catch (Exception ex) { ReportOutputError("Xbox 360", ex); } }
    }

    private void DetectShake()
    {
        if (form != null && form.shakeInputEnabled)
        {
            long elapsed = shakeTimer.ElapsedMilliseconds;
            bool shaked = GetAccel().LengthSquared() >= form.shakeSesitivity;
            if ((shaked && elapsed >= shakedTime + form.shakeDelay) || (shaked && shakedTime == 0L))
            {
                shakedTime = elapsed;
                hasShaked = true;
                Simulate(Config.Value("shake"), click: false);
                DebugPrint("Shaked at time: " + shakedTime, DebugType.SHAKE);
            }
            if (hasShaked && elapsed >= shakedTime + 10)
            {
                Simulate(Config.Value("shake"), click: false, up: true);
                DebugPrint("Shake completed", DebugType.SHAKE);
                hasShaked = false;
            }
        }
        else if (shakeTimer.IsRunning)
        {
            shakeTimer.Stop();
        }
    }

    private void Simulate(string s, bool click = true, bool up = false)
    {
        if (string.IsNullOrEmpty(s)) return;
        if (WindowsActions.TryParseCombo(s, out KeyCode[] combo))
        {
            // Shortcuts (Win+G, Alt+Tab...) fire once on press; there is no meaningful "hold" for a combo.
            if (click || !up) WindowsActions.SendCombo(combo);
            return;
        }
        if (s.StartsWith("key_", StringComparison.Ordinal))
        {
            if (!int.TryParse(s.Substring(4), out int code)) return;
            KeyCode key = (KeyCode)code;
            if (click) WindowsInput.Simulate.Events().Click(key).Invoke();
            else if (up) WindowsInput.Simulate.Events().Release(key).Invoke();
            else WindowsInput.Simulate.Events().Hold(key).Invoke();
        }
        else if (s.StartsWith("mse_", StringComparison.Ordinal))
        {
            if (!int.TryParse(s.Substring(4), out int code)) return;
            ButtonCode btn = (ButtonCode)code;
            if (click)
            {
                WindowsInput.Simulate.Events().Click(btn).Invoke();
            }
            else if (dragToggle)
            {
                if (!up)
                {
                    mouse_toggle_btn.TryGetValue((int)btn, out bool held);
                    if (held) WindowsInput.Simulate.Events().Release(btn).Invoke();
                    else WindowsInput.Simulate.Events().Hold(btn).Invoke();
                    mouse_toggle_btn[(int)btn] = !held;
                }
            }
            else if (up)
            {
                WindowsInput.Simulate.Events().Release(btn).Invoke();
            }
            else
            {
                WindowsInput.Simulate.Events().Hold(btn).Invoke();
            }
        }
    }

    private void HandleCaptureAndProfileCombo()
    {
        const int capture = (int)Button.CAPTURE;
        const int minus = (int)Button.MINUS;

        if (!ProfileSwitchCombo)
        {
            if (buttons_down[capture]) Simulate(captureMapping);
            return;
        }

        if (buttons_down[capture]) captureComboUsed = false;
        if (buttons[capture] && buttons_down[minus])
        {
            captureComboUsed = true;
            CycleProfile();
        }
        if (buttons_up[capture] && !captureComboUsed) Simulate(captureMapping);
    }

    /// <summary>
    /// Capture + Minus: moves to the next profile. A controller with a pinned profile cycles its own;
    /// otherwise the global profile changes. A short rumble confirms the switch.
    /// </summary>
    private void CycleProfile()
    {
        ControllerProfile pinned = ProfileManager.GetAssignedProfile(serial_number);
        ControllerProfile next = ProfileManager.NextProfile(pinned ?? ProfileManager.ActiveProfile);
        if (next == null) return;

        if (pinned != null)
        {
            ProfileManager.AssignProfile(serial_number, next);
            ApplyProfile(next);
        }
        else if (form != null && !form.IsDisposed && form.IsHandleCreated)
        {
            form.BeginInvoke(new Action(() => form.ActivateProfileFromController(next)));
        }
        form?.AppendTextBox($"{DisplayName}: perfil -> {next.Name}\r\n");
        Notifications.ProfileChanged(DisplayName, next.Name);

        SetRumble(160f, 320f, 0.6f);
        System.Threading.Tasks.Task.Delay(ProfileSwitchRumbleMs).ContinueWith(_ => SetRumble(160f, 320f, 0f));
    }

    private void SimulateContinous(int origin, string s)
    {
        if (!string.IsNullOrEmpty(s) && s.StartsWith("joy_", StringComparison.Ordinal))
        {
            if (int.TryParse(s.Substring(4), out int idx) && idx >= 0 && idx < buttons.Length)
            {
                buttons[idx] |= buttons[origin];
            }
        }
    }

    private void DoThingsWithButtons()
    {
        int powerBtn = (isPro || !isLeft || other != null) ? 7 : 9;
        long now = Stopwatch.GetTimestamp();
        if (HomeLongPowerOff && buttons[powerBtn] && buttons_down_timestamp[powerBtn] > 0 &&
            (now - buttons_down_timestamp[powerBtn]) / (double)(Stopwatch.Frequency / 1000.0) > 2000.0)
        {
            if (other != null && other != this) other.PowerOff();
            PowerOff();
            return;
        }

        if (ChangeOrientationDoubleClick && buttons_down[10] && !isPro)
        {
            if (lastDoubleClick != -1 && (buttons_down_timestamp[10] - lastDoubleClick) / (double)(Stopwatch.Frequency / 1000.0) < 300.0)
            {
                if (form != null && PadId >= 0 && PadId < form.con.Count)
                {
                    form.BeginInvoke(new Action(() => form.conBtnClick(form.con[PadId], EventArgs.Empty)));
                }
                lastDoubleClick = buttons_down_timestamp[10];
                return;
            }
            lastDoubleClick = buttons_down_timestamp[10];
        }

        if (PowerOffInactivityMins > 0 && (now - inactivity) / (double)Stopwatch.Frequency > PowerOffInactivityMins * 60.0)
        {
            if (other != null && other != this) other.PowerOff();
            PowerOff();
            return;
        }

        DetectShake();
        HandleCaptureAndProfileCombo();
        if (buttons_down[(int)Button.HOME]) Simulate(homeMapping);
        SimulateContinous((int)Button.CAPTURE, captureMapping);
        SimulateContinous((int)Button.HOME, homeMapping);

        if (isLeft)
        {
            if (buttons_down[4]) Simulate(Config.Value("sl_l"), click: false);
            if (buttons_up[4]) Simulate(Config.Value("sl_l"), click: false, up: true);
            if (buttons_down[5]) Simulate(Config.Value("sr_l"), click: false);
            if (buttons_up[5]) Simulate(Config.Value("sr_l"), click: false, up: true);
            SimulateContinous(4, Config.Value("sl_l"));
            SimulateContinous(5, Config.Value("sr_l"));
        }
        else
        {
            if (buttons_down[4]) Simulate(Config.Value("sl_r"), click: false);
            if (buttons_up[4]) Simulate(Config.Value("sl_r"), click: false, up: true);
            if (buttons_down[5]) Simulate(Config.Value("sr_r"), click: false);
            if (buttons_up[5]) Simulate(Config.Value("sr_r"), click: false, up: true);
            SimulateContinous(4, Config.Value("sl_r"));
            SimulateContinous(5, Config.Value("sr_r"));
        }

        cur_rotation = AHRS.GetEulerAngles();
        float dt = 0.015f;

        if (GyroAnalogSliders && (other != null || isPro))
        {
            Button leftTriggerBtn = isLeft ? Button.SHOULDER_2 : Button.SHOULDER2_2;
            Button rightTriggerBtn = isLeft ? Button.SHOULDER2_2 : Button.SHOULDER_2;
            Joycon leftCon = isLeft ? this : (isPro ? this : other);
            Joycon rightCon = !isLeft ? this : (isPro ? this : other);

            int dLeft = UseFilteredIMU && leftCon.cur_rotation != null
                ? (int)(GyroAnalogSensitivity * (leftCon.cur_rotation[0] - leftCon.cur_rotation[3]))
                : (int)(GyroAnalogSensitivity * (leftCon.gyr_g.Y * dt));
            int dRight = UseFilteredIMU && rightCon.cur_rotation != null
                ? (int)(GyroAnalogSensitivity * (rightCon.cur_rotation[0] - rightCon.cur_rotation[3]))
                : (int)(GyroAnalogSensitivity * (rightCon.gyr_g.Y * dt));

            sliderVal[0] = buttons[(int)leftTriggerBtn] ? (byte)Math.Clamp(sliderVal[0] + dLeft, 0, 255) : (byte)0;
            sliderVal[1] = buttons[(int)rightTriggerBtn] ? (byte)Math.Clamp(sliderVal[1] + dRight, 0, 255) : (byte)0;
        }

        string activeGyroCfg = Config.Value("active_gyro");
        if (activeGyroCfg.StartsWith("joy_", StringComparison.Ordinal) && int.TryParse(activeGyroCfg.Substring(4), out int agIdx) && agIdx >= 0 && agIdx < 20)
        {
            if (GyroHoldToggle)
            {
                if (buttons_down[agIdx] || (other != null && other.buttons_down[agIdx])) active_gyro = true;
                else if (buttons_up[agIdx] || (other != null && other.buttons_up[agIdx])) active_gyro = false;
            }
            else if (buttons_down[agIdx] || (other != null && other.buttons_down[agIdx]))
            {
                active_gyro = !active_gyro;
            }
        }

        if (extraGyroFeature.StartsWith("joy", StringComparison.OrdinalIgnoreCase))
        {
            if (activeGyroCfg == "0" || active_gyro)
            {
                float[] target = extraGyroFeature == "joy_left" ? stick : stick2;
                float dx = UseFilteredIMU ? GyroStickSensitivityX * (cur_rotation[1] - cur_rotation[4]) : GyroStickSensitivityX * (gyr_g.Z * dt);
                float dy = UseFilteredIMU ? -GyroStickSensitivityY * (cur_rotation[0] - cur_rotation[3]) : -GyroStickSensitivityY * (gyr_g.Y * dt);
                float red = GyroStickReduction == 0f ? 1f : GyroStickReduction;
                target[0] = Math.Clamp(target[0] / red + dx, -1f, 1f);
                target[1] = Math.Clamp(target[1] / red + dy, -1f, 1f);
            }
        }
        else if (string.Equals(extraGyroFeature, "mouse", StringComparison.OrdinalIgnoreCase))
        {
            bool leftHanded = AppSettings.GetBool("GyroMouseLeftHanded", false);
            if (!isPro && other != null && !(leftHanded ? isLeft : !isLeft)) return;

            if (activeGyroCfg == "0" || active_gyro)
            {
                int mx = UseFilteredIMU ? (int)(GyroMouseSensitivityX * (cur_rotation[1] - cur_rotation[4])) : (int)(GyroMouseSensitivityX * (gyr_g.Z * dt));
                int my = UseFilteredIMU ? (int)(-GyroMouseSensitivityY * (cur_rotation[0] - cur_rotation[3])) : (int)(-GyroMouseSensitivityY * (gyr_g.Y * dt));
                if (mx != 0 || my != 0) WindowsInput.Simulate.Events().MoveBy(mx, my).Invoke();
            }

            string resetMouseCfg = Config.Value("reset_mouse");
            if (resetMouseCfg.StartsWith("joy_", StringComparison.Ordinal) && int.TryParse(resetMouseCfg.Substring(4), out int rmIdx) && rmIdx >= 0 && rmIdx < 20)
            {
                if (buttons_down[rmIdx] || (other != null && other.buttons_down[rmIdx]))
                {
                    WindowsInput.Simulate.Events().MoveTo(Screen.PrimaryScreen.Bounds.Width / 2, Screen.PrimaryScreen.Bounds.Height / 2).Invoke();
                }
            }
        }
    }

    private void Poll()
    {
        stop_polling = false;
        int errorCount = 0;
        var silentWatch = Stopwatch.StartNew();
        var keepAliveWatch = Stopwatch.StartNew();

        try
        {
            while (!stop_polling && state > state_.NO_JOYCONS)
            {
                if (rumble_obj.HasPending)
                {
                    SendRumble(rumble_obj.GetData());
                }

                int read = ReceiveRaw();
                if (read > 0 && state > state_.DROPPED)
                {
                    state = state_.IMU_DATA_OK;
                    errorCount = 0;
                    silentWatch.Restart();
                    continue;
                }

                if (read == 0)
                {
                    // Timeout (no packet ready): avoid 100% CPU busy loop and keep Bluetooth alive cleanly.
                    if (isBluetooth && silentWatch.ElapsedMilliseconds >= BluetoothKeepAliveMs && keepAliveWatch.ElapsedMilliseconds >= BluetoothKeepAliveMs)
                    {
                        keepAliveWatch.Restart();
                        if (AutoSwitchBluetoothMode)
                        {
                            lock (_hidLock)
                            {
                                if (handle != IntPtr.Zero)
                                {
                                    // Lightweight rumble keepalive / wake report to keep BT HID stream active.
                                    byte[] ping = new byte[49];
                                    ping[0] = 0x10;
                                    ping[1] = global_count;
                                    global_count = (byte)((global_count + 1) & 0x0F);
                                    Array.Copy(default_buf, 0, ping, 2, 8);
                                    int wr = HIDapi.hid_write(handle, ping, new UIntPtr(49u));
                                    if (wr < 0) errorCount++;
                                }
                            }
                        }
                    }

                    long timeoutLimit = isBluetooth ? BluetoothDropTimeoutMs : 3000;
                    if (silentWatch.ElapsedMilliseconds > timeoutLimit && errorCount > 0)
                    {
                        state = state_.DROPPED;
                        form?.AppendTextBox($"{DisplayName} timed out.\r\n");
                        break;
                    }

                    Thread.Sleep(2);
                    continue;
                }

                if (read < 0)
                {
                    errorCount++;
                    if (errorCount > (isBluetooth ? 60 : 30))
                    {
                        state = state_.DROPPED;
                        form?.AppendTextBox($"{DisplayName} disconnected.\r\n");
                        DebugPrint("Connection lost.", DebugType.ALL);
                        break;
                    }
                    Thread.Sleep(5);
                }
            }
        }
        catch (Exception ex)
        {
            DebugPrint($"Poll loop error: {ex.Message}", DebugType.ALL);
            state = state_.DROPPED;
        }
    }

    private int ProcessButtonsAndStick(byte[] reportBuf)
    {
        if (!isSnes)
        {
            stick_raw[0] = reportBuf[6 + (!isLeft ? 3 : 0)];
            stick_raw[1] = reportBuf[7 + (!isLeft ? 3 : 0)];
            stick_raw[2] = reportBuf[8 + (!isLeft ? 3 : 0)];

            if (isPro)
            {
                stick2_raw[0] = reportBuf[6 + (isLeft ? 3 : 0)];
                stick2_raw[1] = reportBuf[7 + (isLeft ? 3 : 0)];
                stick2_raw[2] = reportBuf[8 + (isLeft ? 3 : 0)];
            }

            stick_precal[0] = (ushort)(stick_raw[0] | ((stick_raw[1] & 0x0F) << 8));
            stick_precal[1] = (ushort)((stick_raw[1] >> 4) | (stick_raw[2] << 4));
            stick = CenterSticks(stick_precal, stick_cal, deadzone);

            if (isPro)
            {
                stick2_precal[0] = (ushort)(stick2_raw[0] | ((stick2_raw[1] & 0x0F) << 8));
                stick2_precal[1] = (ushort)((stick2_raw[1] >> 4) | (stick2_raw[2] << 4));
                stick2 = CenterSticks(stick2_precal, stick2_cal, deadzone2);
            }

            if (isLeft && other != null && other != this)
            {
                stick2 = otherStick;
                other.otherStick = stick;
            }
            if (!isLeft && other != null && other != this)
            {
                Array.Copy(stick, stick2, 2);
                stick = otherStick;
                other.otherStick = stick2;
            }
        }

        lock (buttons)
        {
            lock (down_)
            {
                Array.Copy(buttons, down_, buttons.Length);
            }
            buttons = new bool[20];
            buttons[0] = (reportBuf[3 + (isLeft ? 2 : 0)] & (isLeft ? 0x01 : 0x04)) != 0;
            buttons[1] = (reportBuf[3 + (isLeft ? 2 : 0)] & (isLeft ? 0x04 : 0x08)) != 0;
            buttons[3] = (reportBuf[3 + (isLeft ? 2 : 0)] & 0x02) != 0;
            buttons[2] = (reportBuf[3 + (isLeft ? 2 : 0)] & (isLeft ? 0x08 : 0x01)) != 0;
            buttons[7] = (reportBuf[4] & 0x10) != 0;
            buttons[9] = (reportBuf[4] & 0x20) != 0;
            buttons[6] = (reportBuf[4] & 0x01) != 0;
            buttons[8] = (reportBuf[4] & 0x02) != 0;
            buttons[10] = (reportBuf[4] & (isLeft ? 0x08 : 0x04)) != 0;
            buttons[11] = (reportBuf[3 + (isLeft ? 2 : 0)] & 0x40) != 0;
            buttons[12] = (reportBuf[3 + (isLeft ? 2 : 0)] & 0x80) != 0;
            buttons[5] = (reportBuf[3 + (isLeft ? 2 : 0)] & 0x10) != 0;
            buttons[4] = (reportBuf[3 + (isLeft ? 2 : 0)] & 0x20) != 0;

            if (isPro)
            {
                buttons[13] = (reportBuf[3 + (!isLeft ? 2 : 0)] & (!isLeft ? 0x01 : 0x04)) != 0;
                buttons[14] = (reportBuf[3 + (!isLeft ? 2 : 0)] & (!isLeft ? 0x04 : 0x08)) != 0;
                buttons[16] = (reportBuf[3 + (!isLeft ? 2 : 0)] & 0x02) != 0;
                buttons[15] = (reportBuf[3 + (!isLeft ? 2 : 0)] & (isLeft ? 0x01 : 0x08)) != 0;
                buttons[17] = (reportBuf[4] & (!isLeft ? 0x08 : 0x04)) != 0;
                buttons[18] = (reportBuf[3 + (!isLeft ? 2 : 0)] & 0x40) != 0;
                buttons[19] = (reportBuf[3 + (!isLeft ? 2 : 0)] & 0x80) != 0;
            }

            if (other != null && other != this)
            {
                buttons[13] = other.buttons[0];
                buttons[14] = other.buttons[1];
                buttons[16] = other.buttons[3];
                buttons[15] = other.buttons[2];
                buttons[17] = other.buttons[10];
                buttons[18] = other.buttons[11];
                buttons[19] = other.buttons[12];
                if (isLeft)
                {
                    buttons[7] = other.buttons[7];
                    buttons[8] = other.buttons[8];
                }
                else
                {
                    buttons[6] = other.buttons[6];
                }
            }

            UpdateButtonEdges();
        }
        return 0;
    }

    private void UpdateButtonEdges()
    {
        long ts = Stopwatch.GetTimestamp();
        lock (buttons_up)
        {
            lock (buttons_down)
            {
                bool anyChanged = false;
                for (int j = 0; j < buttons.Length; j++)
                {
                    buttons_up[j] = down_[j] & !buttons[j];
                    buttons_down[j] = !down_[j] & buttons[j];
                    if (down_[j] != buttons[j])
                    {
                        buttons_down_timestamp[j] = buttons[j] ? ts : -1L;
                    }
                    if (buttons_up[j] || buttons_down[j]) anyChanged = true;
                }
                if (anyChanged) inactivity = ts;
            }
        }
    }

    private void ExtractIMUValues(byte[] reportBuf, int n = 0)
    {
        if (isSnes) return;

        gyr_r[0] = (short)(reportBuf[19 + n * 12] | ((reportBuf[20 + n * 12] << 8) & 0xFF00));
        gyr_r[1] = (short)(reportBuf[21 + n * 12] | ((reportBuf[22 + n * 12] << 8) & 0xFF00));
        gyr_r[2] = (short)(reportBuf[23 + n * 12] | ((reportBuf[24 + n * 12] << 8) & 0xFF00));
        acc_r[0] = (short)(reportBuf[13 + n * 12] | ((reportBuf[14 + n * 12] << 8) & 0xFF00));
        acc_r[1] = (short)(reportBuf[15 + n * 12] | ((reportBuf[16 + n * 12] << 8) & 0xFF00));
        acc_r[2] = (short)(reportBuf[17 + n * 12] | ((reportBuf[18 + n * 12] << 8) & 0xFF00));

        if (_useCustomImuBias || (form != null && form.allowCalibration))
        {
            float sgn = isLeft ? 1f : -1f;
            acc_g.X = (acc_r[0] - activeData[3]) * (1f / acc_sen[0]) * 4f;
            gyr_g.X = (gyr_r[0] - activeData[0]) * (816f / gyr_sen[0]);
            acc_g.Y = sgn * (acc_r[1] - activeData[4]) * (1f / acc_sen[1]) * 4f;
            gyr_g.Y = -sgn * (gyr_r[1] - activeData[1]) * (816f / gyr_sen[1]);
            acc_g.Z = sgn * (acc_r[2] - activeData[5]) * (1f / acc_sen[2]) * 4f;
            gyr_g.Z = -sgn * (gyr_r[2] - activeData[2]) * (816f / gyr_sen[2]);

            if (form.calibrate)
            {
                form.xA.Add(acc_r[0]); form.xG.Add(gyr_r[0]);
                form.yA.Add(acc_r[1]); form.yG.Add(gyr_r[1]);
                form.zA.Add(acc_r[2]); form.zG.Add(gyr_r[2]);
            }
        }
        else
        {
            short[] offset = isPro ? pro_hor_offset : (isLeft ? left_hor_offset : right_hor_offset);
            int sgn = isLeft ? 1 : -1;

            float accDen0 = Math.Abs(acc_sensiti[0] - acc_neutral[0]) >= 100 ? (acc_sensiti[0] - acc_neutral[0]) : acc_sen[0];
            float accDen1 = Math.Abs(acc_sensiti[1] - acc_neutral[1]) >= 100 ? (acc_sensiti[1] - acc_neutral[1]) : acc_sen[1];
            float accDen2 = Math.Abs(acc_sensiti[2] - acc_neutral[2]) >= 100 ? (acc_sensiti[2] - acc_neutral[2]) : acc_sen[2];

            float gyrDen0 = Math.Abs(gyr_sensiti[0] - gyr_neutral[0]) >= 100 ? (gyr_sensiti[0] - gyr_neutral[0]) : gyr_sen[0];
            float gyrDen1 = Math.Abs(gyr_sensiti[1] - gyr_neutral[1]) >= 100 ? (gyr_sensiti[1] - gyr_neutral[1]) : gyr_sen[1];
            float gyrDen2 = Math.Abs(gyr_sensiti[2] - gyr_neutral[2]) >= 100 ? (gyr_sensiti[2] - gyr_neutral[2]) : gyr_sen[2];

            acc_g.X = (acc_r[0] - offset[0]) * (4f / accDen0);
            gyr_g.X = (gyr_r[0] - gyr_neutral[0]) * (816f / gyrDen0);
            acc_g.Y = sgn * (acc_r[1] - offset[1]) * (4f / accDen1);
            gyr_g.Y = -sgn * (gyr_r[1] - gyr_neutral[1]) * (816f / gyrDen1);
            acc_g.Z = sgn * (acc_r[2] - offset[2]) * (4f / accDen2);
            gyr_g.Z = -sgn * (gyr_r[2] - gyr_neutral[2]) * (816f / gyrDen2);
        }

        if (other == null && !isPro)
        {
            if (isLeft)
            {
                acc_g.X = -acc_g.X;
                acc_g.Y = -acc_g.Y;
                gyr_g.X = -gyr_g.X;
            }
            else
            {
                gyr_g.Y = -gyr_g.Y;
            }
            (acc_g.X, acc_g.Y) = (acc_g.Y, -acc_g.X);
            (gyr_g.X, gyr_g.Y) = (gyr_g.Y, gyr_g.X);
        }

        const float degToRad = 0.0174533f;
        AHRS.Update(gyr_g.X * degToRad, gyr_g.Y * degToRad, gyr_g.Z * degToRad, acc_g.X, acc_g.Y, acc_g.Z);
    }

    public void Begin()
    {
        if (PollThreadObj == null)
        {
            PollThreadObj = new Thread(Poll)
            {
                IsBackground = true,
                Name = $"BetterJoy-Poll-{PadId}-{(isBluetooth ? "BT" : "USB")}"
            };
            PollThreadObj.Start();
            form?.AppendTextBox($"Started polling {DisplayName} ({(isBluetooth ? "Bluetooth" : "USB")}).\r\n");
        }
    }

    internal static float[] CenterSticks(ushort[] vals, ushort[] cal, ushort dz)
    {
        float[] s = new float[2];
        float dx = vals[0] - cal[2];
        float dy = vals[1] - cal[3];
        if (dx * dx + dy * dy < (float)(dz * dz)) return s;

        ushort divX = dx > 0f ? cal[0] : cal[4];
        ushort divY = dy > 0f ? cal[1] : cal[5];
        s[0] = divX > 0 ? Math.Clamp(dx / divX, -1.2f, 1.2f) : 0f;
        s[1] = divY > 0 ? Math.Clamp(dy / divY, -1.2f, 1.2f) : 0f;
        return s;
    }

    internal static short CastStickValue(float v) =>
        (short)Math.Clamp(v * (v > 0f ? 32767f : 32768f), -32768f, 32767f);

    internal static byte CastStickValueByte(float v) =>
        (byte)Math.Clamp(127f - v * 255f, 0f, 255f);

    public void SetRumble(float lowFreqHz, float highFreqHz, float amp)
    {
        if (state > state_.ATTACHED)
        {
            rumble_obj.SetVals(lowFreqHz, highFreqHz, amp);
        }
    }

    private void SendRumble(byte[] buf)
    {
        byte[] packet = new byte[49];
        packet[0] = 0x10;
        packet[1] = global_count;
        global_count = (byte)((global_count + 1) & 0x0F);
        Array.Copy(buf, 0, packet, 2, 8);
        PrintArray(packet, DebugType.RUMBLE, 0u, 0u, "Rumble data sent: {0}");
        lock (_hidLock)
        {
            if (handle != IntPtr.Zero)
            {
                HIDapi.hid_write(handle, packet, new UIntPtr(49u));
            }
        }
    }

    private byte[] SubcommandUnsafe(byte sc, byte[] buf, uint len, bool print = true)
    {
        TrySubcommandUnsafe(sc, buf, len, out byte[] reply, print);
        return reply;
    }

    private bool TrySubcommandUnsafe(byte sc, byte[] buf, uint len, out byte[] reply, bool print = true)
    {
        byte[] packet = new byte[49];
        reply = new byte[49];
        if (handle == IntPtr.Zero) return false;

        Array.Copy(default_buf, 0, packet, 2, 8);
        if (buf != null && len > 0)
        {
            Array.Copy(buf, 0, packet, 11, (int)Math.Min(len, 38u));
        }
        packet[10] = sc;
        packet[1] = global_count;
        packet[0] = 0x01;
        global_count = (byte)((global_count + 1) & 0x0F);

        if (print)
        {
            PrintArray(packet, DebugType.COMMS, len, 11u, $"Subcommand 0x{sc:X2} sent. Data: 0x{{0}}");
        }

        // Write padded 49-byte report if short write fails (helps Windows Bluetooth HID drivers).
        int written = HIDapi.hid_write(handle, packet, new UIntPtr(isBluetooth ? 49u : len + 11u));
        if (written < 0 && !isBluetooth)
        {
            written = HIDapi.hid_write(handle, packet, new UIntPtr(49u));
        }
        if (written < 0) return false;

        for (int tries = 0; tries < 15; tries++)
        {
            int rd = HIDapi.hid_read_timeout(handle, reply, new UIntPtr(49u), 80);
            if (rd < 1)
            {
                DebugPrint("No response.", DebugType.COMMS);
                continue;
            }
            if (print)
            {
                PrintArray(reply, DebugType.COMMS, 48u, 1u, $"Response ID 0x{reply[0]:X2}. Data: 0x{{0}}");
            }
            if (reply[0] == 0x21 && reply[14] == sc)
            {
                return (reply[13] & 0x80) != 0;
            }
        }
        return false;
    }

    private void LoadDefaultCalibrationFromSettings()
    {
        short[] ParseShorts(string key, short[] fallback)
        {
            try
            {
                return AppSettings.GetString(key).Split(',').Select(s => short.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
            }
            catch
            {
                return fallback;
            }
        }

        ushort[] ParseHexUShorts(string key, ushort[] fallback)
        {
            try
            {
                return AppSettings.GetString(key).Split(',').Select(s =>
                {
                    string t = s.Trim();
                    return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? ushort.Parse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                        : ushort.Parse(t, CultureInfo.InvariantCulture);
                }).ToArray();
            }
            catch
            {
                return fallback;
            }
        }

        short[] accDef = ParseShorts("acc_sensiti", new short[] { 16384, 16384, 16384 });
        short[] gyrDef = ParseShorts("gyr_sensiti", new short[] { 18642, 18642, 18642 });
        Array.Copy(accDef, acc_sensiti, Math.Min(3, accDef.Length));
        Array.Copy(gyrDef, gyr_sensiti, Math.Min(3, gyrDef.Length));
        Array.Clear(acc_neutral, 0, 3);
        Array.Clear(gyr_neutral, 0, 3);

        ushort[] calDef = { 0x780, 0x780, 0x780, 0x830, 0x780, 0x780 };
        ushort[] s1 = ParseHexUShorts("stick_cal", calDef);
        Array.Copy(s1, stick_cal, Math.Min(6, s1.Length));
        deadzone = AppSettings.GetUShort("deadzone", 200);

        ushort[] s2 = ParseHexUShorts("stick2_cal", calDef);
        Array.Copy(s2, stick2_cal, Math.Min(6, s2.Length));
        deadzone2 = AppSettings.GetUShort("deadzone2", 200);
    }

    private static bool IsAllSameByte(byte[] data, byte val)
    {
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != val) return false;
        }
        return true;
    }

    private void dump_calibration_data_unsafe()
    {
        if (isSnes || thirdParty)
        {
            LoadDefaultCalibrationFromSettings();
            return;
        }

        HIDapi.hid_set_nonblocking(handle, 0);

        bool spiOk = TryReadSPI(0x80, (byte)(isLeft ? 0x12 : 0x1D), 9u, out byte[] buf);
        bool hasUserCal = spiOk && !IsAllSameByte(buf, 0xFF) && !IsAllSameByte(buf, 0x00);
        if (hasUserCal)
        {
            form?.AppendTextBox("Using user stick calibration data.\r\n");
        }
        else
        {
            spiOk = TryReadSPI(0x60, (byte)(isLeft ? 0x3D : 0x46), 9u, out buf);
            if (!spiOk || IsAllSameByte(buf, 0xFF) || IsAllSameByte(buf, 0x00))
            {
                form?.AppendTextBox("SPI calibration unavailable; using safe default calibration.\r\n");
                LoadDefaultCalibrationFromSettings();
                HIDapi.hid_set_nonblocking(handle, 1);
                return;
            }
            form?.AppendTextBox("Using factory stick calibration data.\r\n");
        }

        stick_cal[!isLeft ? 2 : 0] = (ushort)(((buf[1] << 8) & 0xF00) | buf[0]);
        stick_cal[isLeft ? 1 : 3] = (ushort)((buf[2] << 4) | (buf[1] >> 4));
        stick_cal[isLeft ? 2 : 4] = (ushort)(((buf[4] << 8) & 0xF00) | buf[3]);
        stick_cal[isLeft ? 3 : 5] = (ushort)((buf[5] << 4) | (buf[4] >> 4));
        stick_cal[isLeft ? 4 : 0] = (ushort)(((buf[7] << 8) & 0xF00) | buf[6]);
        stick_cal[!isLeft ? 1 : 5] = (ushort)((buf[8] << 4) | (buf[7] >> 4));

        if (stick_cal.All(v => v == 0))
        {
            LoadDefaultCalibrationFromSettings();
            HIDapi.hid_set_nonblocking(handle, 1);
            return;
        }

        if (isPro)
        {
            bool spi2Ok = TryReadSPI(0x80, (byte)(!isLeft ? 0x12 : 0x1D), 9u, out byte[] buf2);
            bool user2 = spi2Ok && !IsAllSameByte(buf2, 0xFF) && !IsAllSameByte(buf2, 0x00);
            if (!user2)
            {
                spi2Ok = TryReadSPI(0x60, (byte)(!isLeft ? 0x3D : 0x46), 9u, out buf2);
            }
            if (spi2Ok && !IsAllSameByte(buf2, 0xFF) && !IsAllSameByte(buf2, 0x00))
            {
                stick2_cal[isLeft ? 2 : 0] = (ushort)(((buf2[1] << 8) & 0xF00) | buf2[0]);
                stick2_cal[!isLeft ? 1 : 3] = (ushort)((buf2[2] << 4) | (buf2[1] >> 4));
                stick2_cal[!isLeft ? 2 : 4] = (ushort)(((buf2[4] << 8) & 0xF00) | buf2[3]);
                stick2_cal[!isLeft ? 3 : 5] = (ushort)((buf2[5] << 4) | (buf2[4] >> 4));
                stick2_cal[!isLeft ? 4 : 0] = (ushort)(((buf2[7] << 8) & 0xF00) | buf2[6]);
                stick2_cal[isLeft ? 1 : 5] = (ushort)((buf2[8] << 4) | (buf2[7] >> 4));
            }
            if (TryReadSPI(0x60, (byte)(!isLeft ? 0x86 : 0x98), 16u, out byte[] dz2))
            {
                deadzone2 = (ushort)(((dz2[4] << 8) & 0xF00) | dz2[3]);
            }
        }

        if (TryReadSPI(0x60, (byte)(isLeft ? 0x86 : 0x98), 16u, out byte[] dz1))
        {
            deadzone = (ushort)(((dz1[4] << 8) & 0xF00) | dz1[3]);
        }

        if (TryReadSPI(0x80, 0x28, 10u, out byte[] accN)) ReadImuTriple(accN, acc_neutral);
        if (TryReadSPI(0x80, 0x2E, 10u, out byte[] accS)) ReadImuTriple(accS, acc_sensiti);
        if (TryReadSPI(0x80, 0x34, 10u, out byte[] gyrN)) ReadImuTriple(gyrN, gyr_neutral);
        if (TryReadSPI(0x80, 0x3A, 10u, out byte[] gyrS)) ReadImuTriple(gyrS, gyr_sensiti);

        if (gyr_neutral[0] + gyr_neutral[1] + gyr_neutral[2] == -3 ||
            Math.Abs(gyr_neutral[0]) > 100 || Math.Abs(gyr_neutral[1]) > 100 || Math.Abs(gyr_neutral[2]) > 100 ||
            Math.Abs(gyr_sensiti[0] - gyr_neutral[0]) < 100)
        {
            if (TryReadSPI(0x60, 0x20, 10u, out byte[] fAccN)) ReadImuTriple(fAccN, acc_neutral);
            if (TryReadSPI(0x60, 0x26, 10u, out byte[] fAccS)) ReadImuTriple(fAccS, acc_sensiti);
            if (TryReadSPI(0x60, 0x2C, 10u, out byte[] fGyrN)) ReadImuTriple(fGyrN, gyr_neutral);
            if (TryReadSPI(0x60, 0x32, 10u, out byte[] fGyrS)) ReadImuTriple(fGyrS, gyr_sensiti);
        }

        if (TryReadSPI(0x60, 0x50, 12u, out byte[] colorBytes) && !IsAllSameByte(colorBytes, 0xFF))
        {
            BodyColor = Color.FromArgb(colorBytes[0], colorBytes[1], colorBytes[2]);
            ButtonsColor = Color.FromArgb(colorBytes[3], colorBytes[4], colorBytes[5]);
        }

        HIDapi.hid_set_nonblocking(handle, 1);
    }

    internal static void ReadImuTriple(byte[] src, short[] dst)
    {
        if (src.Length < 6) return;
        dst[0] = (short)(src[0] | ((src[1] << 8) & 0xFF00));
        dst[1] = (short)(src[2] | ((src[3] << 8) & 0xFF00));
        dst[2] = (short)(src[4] | ((src[5] << 8) & 0xFF00));
    }

    private bool TryReadSPI(byte addr1, byte addr2, uint len, out byte[] result, bool print = false)
    {
        byte[] buf = { addr2, addr1, 0, 0, (byte)len };
        result = new byte[len];
        for (int i = 0; i < 6; i++)
        {
            if (TrySubcommandUnsafe(0x10, buf, 5u, out byte[] rsp, print: false) &&
                rsp.Length >= 20 + len && rsp[15] == addr2 && rsp[16] == addr1)
            {
                Array.Copy(rsp, 20, result, 0, (int)len);
                if (print) PrintArray(result, DebugType.COMMS, len);
                return true;
            }
        }
        return false;
    }

    private void PrintArray<T>(T[] arr, DebugType d = DebugType.NONE, uint len = 0u, uint start = 0u, string format = "{0}")
    {
        if (d != debug_type && debug_type != DebugType.ALL) return;
        if (len == 0) len = (uint)arr.Length;
        string text = "";
        for (int i = 0; i < len && (i + start) < arr.Length; i++)
        {
            text += arr[i + start] switch
            {
                byte b => $"{b:X2} ",
                float f => $"{f:F} ",
                _ => $"{arr[i + start]} "
            };
        }
        DebugPrint(string.Format(format, text), d);
    }

    private static OutputControllerXbox360InputState MapToXbox360Input(Joycon input)
    {
        OutputControllerXbox360InputState result = default;
        bool swapAB = input.swapAB;
        bool swapXY = input.swapXY;
        bool isPro = input.isPro;
        bool isLeft = input.isLeft;
        bool isSnes = input.isSnes;
        Joycon other = input.other;
        bool gyroAnalogSliders = input.GyroAnalogSliders;
        bool[] btns = input.buttons;
        float[] stk = input.stick;
        float[] stk2 = input.stick2;
        byte[] sliders = input.sliderVal;

        if (isPro)
        {
            result.a = btns[!swapAB ? 13 : 14];
            result.b = btns[!swapAB ? 14 : 13];
            result.y = btns[!swapXY ? 16 : 15];
            result.x = btns[!swapXY ? 15 : 16];
            result.dpad_up = btns[3];
            result.dpad_down = btns[0];
            result.dpad_left = btns[2];
            result.dpad_right = btns[1];
            result.back = btns[6];
            result.start = btns[8];
            result.guide = btns[7];
            result.shoulder_left = btns[11];
            result.shoulder_right = btns[18];
            result.thumb_stick_left = btns[10];
            result.thumb_stick_right = btns[17];
        }
        else if (other != null)
        {
            result.a = btns[swapAB ? (!isLeft ? 1 : 14) : (isLeft ? 13 : 0)];
            result.b = btns[!swapAB ? (!isLeft ? 1 : 14) : (isLeft ? 13 : 0)];
            result.y = btns[swapXY ? (isLeft ? 15 : 2) : (isLeft ? 16 : 3)];
            result.x = btns[!swapXY ? (isLeft ? 15 : 2) : (isLeft ? 16 : 3)];
            result.dpad_up = btns[isLeft ? 3 : 16];
            result.dpad_down = btns[!isLeft ? 13 : 0];
            result.dpad_left = btns[isLeft ? 2 : 15];
            result.dpad_right = btns[isLeft ? 1 : 14];
            result.back = btns[6];
            result.start = btns[8];
            result.guide = btns[7];
            result.shoulder_left = btns[isLeft ? 11 : 18];
            result.shoulder_right = btns[isLeft ? 18 : 11];
            result.thumb_stick_left = btns[isLeft ? 10 : 17];
            result.thumb_stick_right = btns[isLeft ? 17 : 10];
        }
        else
        {
            result.a = btns[swapAB ? (!isLeft ? 3 : 0) : (!isLeft ? 1 : 2)];
            result.b = btns[!swapAB ? (!isLeft ? 3 : 0) : (!isLeft ? 1 : 2)];
            result.y = btns[swapXY ? (isLeft ? 3 : 0) : (isLeft ? 1 : 2)];
            result.x = btns[!swapXY ? (isLeft ? 3 : 0) : (isLeft ? 1 : 2)];
            result.back = btns[6] | btns[7];
            result.start = btns[8] | btns[9];
            result.shoulder_left = btns[4];
            result.shoulder_right = btns[5];
            result.thumb_stick_left = btns[10];
        }

        if (Config.Value("home") != "0") result.guide = false;

        if (!isSnes)
        {
            if (other != null || isPro)
            {
                result.axis_left_x = CastStickValue((other == input && !isLeft) ? stk2[0] : stk[0]);
                result.axis_left_y = CastStickValue((other == input && !isLeft) ? stk2[1] : stk[1]);
                result.axis_right_x = CastStickValue((other == input && !isLeft) ? stk[0] : stk2[0]);
                result.axis_right_y = CastStickValue((other == input && !isLeft) ? stk[1] : stk2[1]);
            }
            else
            {
                result.axis_left_y = CastStickValue((isLeft ? 1f : -1f) * stk[0]);
                result.axis_left_x = CastStickValue((!isLeft ? 1f : -1f) * stk[1]);
            }
        }

        if (other != null || isPro)
        {
            byte lv = gyroAnalogSliders ? sliders[0] : byte.MaxValue;
            byte rv = gyroAnalogSliders ? sliders[1] : byte.MaxValue;
            result.trigger_left = (byte)(btns[isLeft ? 12 : 19] ? lv : 0);
            result.trigger_right = (byte)(btns[isLeft ? 19 : 12] ? rv : 0);
        }
        else
        {
            result.trigger_left = (byte)(btns[isLeft ? 12 : 11] ? 255 : 0);
            result.trigger_right = (byte)(btns[isLeft ? 11 : 12] ? 255 : 0);
        }
        return result;
    }

    public static OutputControllerDualShock4InputState MapToDualShock4Input(Joycon input)
    {
        OutputControllerDualShock4InputState result = default;
        bool swapAB = input.swapAB;
        bool swapXY = input.swapXY;
        bool isPro = input.isPro;
        bool isLeft = input.isLeft;
        bool isSnes = input.isSnes;
        Joycon other = input.other;
        bool gyroAnalogSliders = input.GyroAnalogSliders;
        bool[] btns = input.buttons;
        float[] stk = input.stick;
        float[] stk2 = input.stick2;
        byte[] sliders = input.sliderVal;

        if (isPro)
        {
            result.cross = btns[!swapAB ? 13 : 14];
            result.circle = btns[!swapAB ? 14 : 13];
            result.triangle = btns[!swapXY ? 16 : 15];
            result.square = btns[!swapXY ? 15 : 16];
            result.dPad = ComputeDpad(btns[3], btns[0], btns[2], btns[1]);
            result.share = btns[9];
            result.options = btns[8];
            result.ps = btns[7];
            result.touchpad = btns[6];
            result.shoulder_left = btns[11];
            result.shoulder_right = btns[18];
            result.thumb_left = btns[10];
            result.thumb_right = btns[17];
        }
        else if (other != null)
        {
            result.cross = !swapAB ? btns[isLeft ? 13 : 0] : btns[!isLeft ? 1 : 14];
            result.circle = swapAB ? btns[isLeft ? 13 : 0] : btns[!isLeft ? 1 : 14];
            result.triangle = !swapXY ? btns[isLeft ? 16 : 3] : btns[isLeft ? 15 : 2];
            result.square = swapXY ? btns[isLeft ? 16 : 3] : btns[isLeft ? 15 : 2];
            result.dPad = ComputeDpad(btns[isLeft ? 3 : 16], btns[!isLeft ? 13 : 0], btns[isLeft ? 2 : 15], btns[isLeft ? 1 : 14]);
            result.share = btns[9];
            result.options = btns[8];
            result.ps = btns[7];
            result.touchpad = btns[6];
            result.shoulder_left = btns[isLeft ? 11 : 18];
            result.shoulder_right = btns[isLeft ? 18 : 11];
            result.thumb_left = btns[isLeft ? 10 : 17];
            result.thumb_right = btns[isLeft ? 17 : 10];
        }
        else
        {
            result.cross = !swapAB ? btns[!isLeft ? 1 : 2] : btns[!isLeft ? 3 : 0];
            result.circle = swapAB ? btns[!isLeft ? 1 : 2] : btns[!isLeft ? 3 : 0];
            result.triangle = !swapXY ? btns[isLeft ? 1 : 2] : btns[isLeft ? 3 : 0];
            result.square = swapXY ? btns[isLeft ? 1 : 2] : btns[isLeft ? 3 : 0];
            result.ps = btns[6] | btns[7];
            result.options = btns[8] | btns[9];
            result.shoulder_left = btns[4];
            result.shoulder_right = btns[5];
            result.thumb_left = btns[10];
        }

        if (Config.Value("home") != "0") result.ps = false;

        if (!isSnes)
        {
            if (other != null || isPro)
            {
                result.thumb_left_x = CastStickValueByte((other == input && !isLeft) ? -stk2[0] : -stk[0]);
                result.thumb_left_y = CastStickValueByte((other == input && !isLeft) ? stk2[1] : stk[1]);
                result.thumb_right_x = CastStickValueByte((other == input && !isLeft) ? -stk[0] : -stk2[0]);
                result.thumb_right_y = CastStickValueByte((other == input && !isLeft) ? stk[1] : stk2[1]);
            }
            else
            {
                result.thumb_left_y = CastStickValueByte((isLeft ? 1f : -1f) * stk[0]);
                result.thumb_left_x = CastStickValueByte((isLeft ? 1f : -1f) * stk[1]);
            }
        }

        if (other != null || isPro)
        {
            byte lv = gyroAnalogSliders ? sliders[0] : byte.MaxValue;
            byte rv = gyroAnalogSliders ? sliders[1] : byte.MaxValue;
            result.trigger_left_value = (byte)(btns[isLeft ? 12 : 19] ? lv : 0);
            result.trigger_right_value = (byte)(btns[isLeft ? 19 : 12] ? rv : 0);
        }
        else
        {
            result.trigger_left_value = (byte)(btns[isLeft ? 12 : 11] ? 255 : 0);
            result.trigger_right_value = (byte)(btns[isLeft ? 11 : 12] ? 255 : 0);
        }

        result.trigger_left = result.trigger_left_value > 0;
        result.trigger_right = result.trigger_right_value > 0;
        return result;
    }

    internal static DpadDirection ComputeDpad(bool up, bool down, bool left, bool right)
    {
        if (up)
        {
            if (left) return DpadDirection.Northwest;
            if (right) return DpadDirection.Northeast;
            return DpadDirection.North;
        }
        if (down)
        {
            if (left) return DpadDirection.Southwest;
            if (right) return DpadDirection.Southeast;
            return DpadDirection.South;
        }
        if (left) return DpadDirection.West;
        if (right) return DpadDirection.East;
        return DpadDirection.None;
    }
}
