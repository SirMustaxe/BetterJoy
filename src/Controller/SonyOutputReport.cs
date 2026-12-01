using System;
using Force.Crc32;

namespace BetterJoyForCemu.Controller;

/// <summary>Rumble, light bar and player-LED state to send to a PlayStation controller.</summary>
public readonly record struct SonyOutputState(byte StrongMotor, byte WeakMotor, byte Red, byte Green, byte Blue, int Player);

/// <summary>
/// Builds DualShock 4 / DualSense output reports (layout from the Linux hid-playstation driver).
///   DualSense: USB 0x02 (48 bytes), Bluetooth 0x31 (78 bytes, common block at offset 3, CRC32 at the end).
///   DualShock 4: USB 0x05 (32 bytes), Bluetooth 0x11 (78 bytes, common block at offset 3, CRC32 at the end).
/// Bluetooth reports are checksummed with CRC32 over 0xA2 followed by the report; the controller drops
/// reports with a wrong CRC.
/// </summary>
public static class SonyOutputReport
{
    private const byte BtOutputSeed = 0xA2;

    // DualSense flags
    private const byte DsFlag0CompatibleVibration = 0x01;
    private const byte DsFlag0HapticsSelect = 0x02;
    private const byte DsFlag1LightbarControl = 0x04;
    private const byte DsFlag1PlayerIndicatorControl = 0x10;
    private const byte DsFlag2LightbarSetupControl = 0x02;
    private const byte DsLightbarSetupLightOut = 0x02; // fade out the default blue so our colour applies

    // DS4 flags
    private const byte Ds4Flag0Motor = 0x01;
    private const byte Ds4Flag0Led = 0x02;
    private const byte Ds4BtHwControl = 0xC0; // HID + CRC32

    /// <summary>The five DualSense player LEDs, centred patterns like on PS5 (player 1..4).</summary>
    public static byte PlayerLeds(int player) => player switch
    {
        1 => 0x04,
        2 => 0x0A,
        3 => 0x15,
        4 => 0x1B,
        _ => 0x00
    };

    /// <summary>Light-bar colour per player, PS4-style (blue, red, green, pink).</summary>
    public static (byte R, byte G, byte B) PlayerColor(int player) => player switch
    {
        2 => (200, 0, 0),
        3 => (0, 180, 0),
        4 => (200, 0, 120),
        _ => (0, 0, 200)
    };

    public static byte[] Build(SonyModel model, bool bluetooth, byte sequence, SonyOutputState s) =>
        model == SonyModel.DualSense ? BuildDualSense(bluetooth, sequence, s) : BuildDs4(bluetooth, s);

    private static byte[] BuildDualSense(bool bluetooth, byte sequence, SonyOutputState s)
    {
        byte[] r;
        int o;
        if (bluetooth)
        {
            r = new byte[78];
            r[0] = 0x31;
            r[1] = (byte)((sequence & 0x0F) << 4);
            r[2] = 0x10; // tag: output report
            o = 3;
        }
        else
        {
            r = new byte[48];
            r[0] = 0x02;
            o = 1;
        }

        r[o + 0] = DsFlag0CompatibleVibration | DsFlag0HapticsSelect;
        r[o + 1] = DsFlag1LightbarControl | DsFlag1PlayerIndicatorControl;
        r[o + 2] = s.WeakMotor;    // right motor (high frequency)
        r[o + 3] = s.StrongMotor;  // left motor (low frequency)
        r[o + 38] = DsFlag2LightbarSetupControl;
        r[o + 41] = DsLightbarSetupLightOut;
        r[o + 43] = PlayerLeds(s.Player);
        r[o + 44] = s.Red;
        r[o + 45] = s.Green;
        r[o + 46] = s.Blue;

        if (bluetooth) WriteCrc(r);
        return r;
    }

    private static byte[] BuildDs4(bool bluetooth, SonyOutputState s)
    {
        byte[] r;
        int o;
        if (bluetooth)
        {
            r = new byte[78];
            r[0] = 0x11;
            r[1] = Ds4BtHwControl;
            r[2] = 0x00; // audio control
            o = 3;
        }
        else
        {
            r = new byte[32];
            r[0] = 0x05;
            o = 1;
        }

        r[o + 0] = Ds4Flag0Motor | Ds4Flag0Led;
        r[o + 3] = s.WeakMotor;    // right (small) motor
        r[o + 4] = s.StrongMotor;  // left (big) motor
        r[o + 5] = s.Red;
        r[o + 6] = s.Green;
        r[o + 7] = s.Blue;

        if (bluetooth) WriteCrc(r);
        return r;
    }

    /// <summary>CRC32 of (0xA2 + report without its last 4 bytes), little-endian in the last 4 bytes.</summary>
    internal static void WriteCrc(byte[] r)
    {
        uint crc = Crc32Algorithm.Compute(new[] { BtOutputSeed });
        crc = Crc32Algorithm.Append(crc, r, 0, r.Length - 4);
        BitConverter.GetBytes(crc).CopyTo(r, r.Length - 4);
    }

    /// <summary>True when the last 4 bytes hold the correct Bluetooth CRC (used by tests).</summary>
    internal static bool HasValidCrc(byte[] r)
    {
        uint crc = Crc32Algorithm.Append(Crc32Algorithm.Compute(new[] { BtOutputSeed }), r, 0, r.Length - 4);
        return BitConverter.ToUInt32(r, r.Length - 4) == crc;
    }
}
