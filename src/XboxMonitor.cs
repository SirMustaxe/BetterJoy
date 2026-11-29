using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BetterJoyForCemu;

/// <summary>An Xbox controller seen through XInput.</summary>
public sealed record XboxPadStatus(int UserIndex, bool Wireless, int BatteryLevel)
{
    public string DisplayName => Loc.Pick($"Comando Xbox {UserIndex + 1}", $"Xbox controller {UserIndex + 1}");

    /// <summary>Battery level 0–4 for alerts; 4 for wired controllers (no battery).</summary>
    public string BatteryText => !Wireless
        ? Loc.Pick("com fio", "wired")
        : BatteryLevel switch
        {
            0 => Loc.Pick("bateria vazia", "battery empty"),
            1 => Loc.Pick("bateria fraca", "battery low"),
            3 => Loc.Pick("bateria média", "battery medium"),
            _ => Loc.Pick("bateria cheia", "battery full")
        };
}

/// <summary>
/// Xbox controllers already work natively in Windows, so BetterJoy only monitors them through XInput: list them
/// and raise battery alerts. It never creates a virtual pad for them (that would double the input). Virtual pads
/// created by BetterJoy itself report as wired, so they never trigger battery alerts.
/// </summary>
public static class XboxMonitor
{
    public const string EnabledKey = "XboxBatteryMonitor";
    private const int MaxControllers = 4;
    private const int ErrorSuccess = 0;
    private const byte BatteryDevTypeGamepad = 0x00;
    private const byte BatteryTypeDisconnected = 0x00;
    private const byte BatteryTypeWired = 0x01;
    private const byte BatteryTypeAlkaline = 0x02;
    private const byte BatteryTypeNimh = 0x03;

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputBatteryInformation
    {
        public byte BatteryType;
        public byte BatteryLevel; // 0 empty, 1 low, 2 medium, 3 full
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(uint userIndex, byte devType, out XInputBatteryInformation info);

    public static IReadOnlyList<XboxPadStatus> GetConnected()
    {
        var list = new List<XboxPadStatus>();
        try
        {
            for (uint i = 0; i < MaxControllers; i++)
            {
                if (XInputGetState(i, out _) != ErrorSuccess) continue;
                if (XInputGetBatteryInformation(i, BatteryDevTypeGamepad, out XInputBatteryInformation b) != ErrorSuccess) continue;
                if (b.BatteryType == BatteryTypeDisconnected) continue;
                bool wireless = b.BatteryType is BatteryTypeAlkaline or BatteryTypeNimh;
                list.Add(new XboxPadStatus((int)i, wireless, ToLevel(b.BatteryLevel)));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Warn("XInput", "XInput 1.4 unavailable: Xbox battery monitoring disabled", ex, toUi: false);
        }
        return list;
    }

    /// <summary>XInput battery level (0..3) to the 0–4 scale used by battery alerts.</summary>
    internal static int ToLevel(byte xinputLevel) => xinputLevel switch
    {
        0 => 0,
        1 => 1,
        2 => 3,
        _ => 4
    };

    /// <summary>Alerts for wireless Xbox controllers (called every 10 s).</summary>
    public static IReadOnlyList<XboxPadStatus> SampleBatteries()
    {
        if (!AppSettings.GetBool(EnabledKey, true)) return Array.Empty<XboxPadStatus>();
        IReadOnlyList<XboxPadStatus> pads = GetConnected();
        foreach (XboxPadStatus p in pads)
        {
            if (p.Wireless) Notifications.CheckBattery("xinput-" + p.UserIndex, p.DisplayName, p.BatteryLevel, charging: false);
        }
        return pads;
    }
}
