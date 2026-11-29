using System;

namespace BetterJoyForCemu.Controller;

public enum SonyModel
{
    DualShock4,
    DualSense
}

/// <summary>One decoded PlayStation controller input report.</summary>
public sealed class SonyState
{
    public byte LeftX, LeftY, RightX, RightY;   // 0..255, 128 = centre, Y grows downwards
    public byte L2, R2;                          // analog triggers 0..255
    public DpadDirection Dpad = DpadDirection.None;
    public bool Square, Cross, Circle, Triangle;
    public bool L1, R1, L2Button, R2Button;
    public bool Share, Options, L3, R3;          // Share = "Create" on DualSense
    public bool PS, Touchpad, Mute;
    public bool HasMotion;
    public short GyroX, GyroY, GyroZ;            // raw, see SonyReportParser.GyroCountsPerDps
    public short AccelX, AccelY, AccelZ;         // raw, see SonyReportParser.AccelCountsPerG
    public int BatteryPercent = -1;              // -1 = unknown
    public bool Charging;
}

/// <summary>
/// Pure decoding of DualShock 4 and DualSense input reports (no I/O, unit-tested).
///
/// The common state block (after the report ID, plus a header on Bluetooth) is:
///   DualSense: LX LY RX RY L2 R2 counter btn0 btn1 btn2 ... gyro@15 accel@21 ... battery@52
///   DualShock4: LX LY RX RY btn0 btn1 btn2(+counter) L2 R2 ... gyro@12 accel@18 ... battery@29
/// USB input report 0x01 has the block at byte 1. Bluetooth uses report 0x31 (DualSense, block at byte 2) or
/// 0x11 (DS4, block at byte 3) once a calibration feature report has been read; before that the controller sends
/// a reduced 0x01 report without motion data.
/// </summary>
public static class SonyReportParser
{
    public const ushort SonyVendorId = 0x054C;
    public const ushort Ds4V1ProductId = 0x05C4;
    public const ushort Ds4V2ProductId = 0x09CC;
    public const ushort DualSenseProductId = 0x0CE6;
    public const ushort DualSenseEdgeProductId = 0x0DF2;

    /// <summary>Both controllers report ±2000 °/s and ±4 g over int16 (factory scale, no per-unit calibration).</summary>
    public const float GyroCountsPerDps = 16.384f;
    public const float AccelCountsPerG = 8192f;

    public static SonyModel? ModelFor(ushort vendorId, ushort productId)
    {
        if (vendorId != SonyVendorId) return null;
        return productId switch
        {
            Ds4V1ProductId or Ds4V2ProductId => SonyModel.DualShock4,
            DualSenseProductId or DualSenseEdgeProductId => SonyModel.DualSense,
            _ => null
        };
    }

    /// <summary>Feature report that switches a Bluetooth controller to full reports (calibration data).</summary>
    public static byte FullReportFeatureId(SonyModel model) => model == SonyModel.DualSense ? (byte)0x05 : (byte)0x02;

    public static int FullReportFeatureLength(SonyModel model) => model == SonyModel.DualSense ? 41 : 37;

    /// <summary>Decodes a report; returns null for reports that carry no input state.</summary>
    public static SonyState Parse(SonyModel model, byte[] r, int length)
    {
        if (r == null || length < 10) return null;
        byte id = r[0];
        return model == SonyModel.DualSense ? ParseDualSense(r, length, id) : ParseDs4(r, length, id);
    }

    private static SonyState ParseDualSense(byte[] r, int length, byte id)
    {
        if (id == 0x31 && length >= 2 + 53) return ParseDualSenseFull(r, 2);   // Bluetooth full report
        if (id == 0x01 && length >= 1 + 53) return ParseDualSenseFull(r, 1);   // USB
        if (id == 0x01 && length >= 10) return ParseSimple(r);                 // Bluetooth reduced report
        return null;
    }

    private static SonyState ParseDualSenseFull(byte[] r, int o)
    {
        var s = new SonyState
        {
            LeftX = r[o], LeftY = r[o + 1], RightX = r[o + 2], RightY = r[o + 3],
            L2 = r[o + 4], R2 = r[o + 5]
        };
        DecodeButtons(s, r[o + 7], r[o + 8], r[o + 9]);
        s.Mute = (r[o + 9] & 0x04) != 0;
        s.HasMotion = true;
        s.GyroX = Int16(r, o + 15); s.GyroY = Int16(r, o + 17); s.GyroZ = Int16(r, o + 19);
        s.AccelX = Int16(r, o + 21); s.AccelY = Int16(r, o + 23); s.AccelZ = Int16(r, o + 25);
        byte battery = r[o + 52];
        int level = battery & 0x0F;      // 0..10 (tens of percent)
        int status = battery >> 4;       // 0 discharging, 1 charging, 2 full
        s.BatteryPercent = status == 2 ? 100 : Math.Min(100, level * 10 + 5);
        s.Charging = status == 1;
        return s;
    }

    private static SonyState ParseDs4(byte[] r, int length, byte id)
    {
        if (id == 0x11 && length >= 3 + 30) return ParseDs4Full(r, 3);   // Bluetooth full report
        if (id == 0x01 && length >= 1 + 30) return ParseDs4Full(r, 1);   // USB
        if (id == 0x01 && length >= 10) return ParseSimple(r);           // Bluetooth reduced report
        return null;
    }

    private static SonyState ParseDs4Full(byte[] r, int o)
    {
        var s = new SonyState
        {
            LeftX = r[o], LeftY = r[o + 1], RightX = r[o + 2], RightY = r[o + 3],
            L2 = r[o + 7], R2 = r[o + 8]
        };
        DecodeButtons(s, r[o + 4], r[o + 5], r[o + 6]);
        s.HasMotion = true;
        s.GyroX = Int16(r, o + 12); s.GyroY = Int16(r, o + 14); s.GyroZ = Int16(r, o + 16);
        s.AccelX = Int16(r, o + 18); s.AccelY = Int16(r, o + 20); s.AccelZ = Int16(r, o + 22);
        byte battery = r[o + 29];
        bool cable = (battery & 0x10) != 0;
        int level = battery & 0x0F;      // 0..8 on battery, 0..11 on cable
        s.BatteryPercent = Math.Min(100, cable ? level * 100 / 11 : level * 100 / 8);
        s.Charging = cable && level < 11;
        return s;
    }

    /// <summary>Reduced Bluetooth report 0x01 (both models): sticks, buttons, triggers, no motion.</summary>
    private static SonyState ParseSimple(byte[] r)
    {
        var s = new SonyState
        {
            LeftX = r[1], LeftY = r[2], RightX = r[3], RightY = r[4],
            L2 = r[8], R2 = r[9]
        };
        DecodeButtons(s, r[5], r[6], r[7]);
        return s;
    }

    private static void DecodeButtons(SonyState s, byte b0, byte b1, byte b2)
    {
        s.Dpad = (b0 & 0x0F) switch
        {
            0 => DpadDirection.North,
            1 => DpadDirection.Northeast,
            2 => DpadDirection.East,
            3 => DpadDirection.Southeast,
            4 => DpadDirection.South,
            5 => DpadDirection.Southwest,
            6 => DpadDirection.West,
            7 => DpadDirection.Northwest,
            _ => DpadDirection.None
        };
        s.Square = (b0 & 0x10) != 0;
        s.Cross = (b0 & 0x20) != 0;
        s.Circle = (b0 & 0x40) != 0;
        s.Triangle = (b0 & 0x80) != 0;
        s.L1 = (b1 & 0x01) != 0;
        s.R1 = (b1 & 0x02) != 0;
        s.L2Button = (b1 & 0x04) != 0;
        s.R2Button = (b1 & 0x08) != 0;
        s.Share = (b1 & 0x10) != 0;
        s.Options = (b1 & 0x20) != 0;
        s.L3 = (b1 & 0x40) != 0;
        s.R3 = (b1 & 0x80) != 0;
        s.PS = (b2 & 0x01) != 0;
        s.Touchpad = (b2 & 0x02) != 0;
    }

    /// <summary>Battery percentage to the 0–4 level used by battery alerts.</summary>
    public static int ToBatteryLevel(int percent) => percent switch
    {
        < 0 => 4,          // unknown: never alert
        <= 10 => 0,
        <= 25 => 1,
        <= 50 => 2,
        <= 90 => 3,
        _ => 4
    };

    private static short Int16(byte[] r, int i) => (short)(r[i] | (r[i + 1] << 8));
}
