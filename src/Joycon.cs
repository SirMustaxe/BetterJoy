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

public partial class Joycon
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

    public string path = string.Empty;
    public bool isPro;
    public bool isSnes;
    private readonly bool isUSB;
    private readonly bool isBluetooth;
    private Joycon _other;
    public bool active_gyro;
    // Auto power-off: buttons and real stick movement count as activity (see InactivityTracker).
    private readonly InactivityTracker _inactivity = new(DateTime.UtcNow);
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
    private readonly ushort[] stick_cal = new ushort[6];
    private ushort deadzone;
    private readonly ushort[] stick_precal = new ushort[2];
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
                form?.AppendTextBox(Loc.Pick("Ligação por USB.\r\n", "Using USB connection.\r\n"));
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
                    form?.AppendTextBox(Loc.Pick("A reiniciar a ligação USB...\r\n", "Resetting USB connection...\r\n"));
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
                form?.AppendTextBox(Loc.Pick("Ligação por Bluetooth.\r\n", "Using Bluetooth connection.\r\n"));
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
        form?.AppendTextBox(Loc.Pick($"{DisplayName} desligado para poupar bateria.\r\n", $"Powered off {DisplayName} to save battery.\r\n"));
    }

    // Virtual-pad updates run ~120 times per second: log the first failure per controller, not every report.
    private bool _outputErrorReported;

    private void ReportOutputError(string target, Exception ex)
    {
        if (_outputErrorReported) return;
        _outputErrorReported = true;
        AppLog.Warn("ViGEm", Loc.Pick($"{DisplayName}: falha a enviar input para o comando virtual {target} (ViGEmBus)", $"{DisplayName}: failed to send input to the virtual {target} pad (ViGEmBus)"), ex);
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
                (battery, IsCharging) = SwitchReportParser.ParseBattery(report);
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
                        form?.AppendTextBox(Loc.Pick($"{DisplayName} deixou de responder.\r\n", $"{DisplayName} timed out.\r\n"));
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
                        form?.AppendTextBox(Loc.Pick($"{DisplayName} desligou-se.\r\n", $"{DisplayName} disconnected.\r\n"));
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
            ushort[] primary = SwitchReportParser.ParsePrimaryStick(reportBuf, isLeft);
            stick_precal[0] = primary[0];
            stick_precal[1] = primary[1];
            stick = CenterSticks(stick_precal, stick_cal, deadzone);

            if (isPro)
            {
                ushort[] secondary = SwitchReportParser.ParseSecondaryStick(reportBuf, isLeft);
                stick2_precal[0] = secondary[0];
                stick2_precal[1] = secondary[1];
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

            float[] s1 = stick ?? new float[2];
            float[] s2 = stick2 ?? new float[2];
            _inactivity.ObserveSticks(s1[0], s1[1], s2[0], s2[1], DateTime.UtcNow);
        }

        lock (buttons)
        {
            lock (down_)
            {
                Array.Copy(buttons, down_, buttons.Length);
            }
            buttons = SwitchReportParser.ParseButtons(reportBuf, isLeft, isPro);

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
            form?.AppendTextBox(Loc.Pick("A ler ", "Started polling ") + $"{DisplayName} ({(isBluetooth ? "Bluetooth" : "USB")}).\r\n");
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

}
