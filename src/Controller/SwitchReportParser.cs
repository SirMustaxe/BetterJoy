namespace BetterJoyForCemu.Controller;

/// <summary>
/// Pure decoding of Nintendo Switch controller input reports (standard full report 0x30, subcommand reply
/// 0x21 and the 0x31 NFC/IR variant, which all share the same header layout). No state, no I/O: unit-tested.
///
/// Layout (byte index in the HID report, report ID at [0]):
///   [1] timer, [2] battery (high nibble) + connection info, [3..5] buttons (right, shared, left),
///   [6..8] left stick (12-bit X/Y), [9..11] right stick, [13..48] three 12-byte IMU samples
///   (accel X/Y/Z then gyro X/Y/Z, little-endian int16).
/// </summary>
public static class SwitchReportParser
{
    public const int ButtonCount = 20;
    public const int ImuSampleSize = 12;
    private const int ImuStart = 13;
    private const int LeftStickOffset = 6;
    private const int RightStickOffset = 9;

    /// <summary>Report IDs that carry the standard button/stick header.</summary>
    public static bool HasStandardHeader(byte reportId) => reportId is 0x21 or 0x30 or 0x31;

    /// <summary>Report IDs that carry three IMU samples.</summary>
    public static bool HasImu(byte reportId) => reportId is 0x30 or 0x31;

    /// <summary>Decodes a 12-bit X/Y stick pair starting at <paramref name="offset"/>.</summary>
    public static ushort[] ParseStick(byte[] report, int offset)
    {
        byte b0 = report[offset], b1 = report[offset + 1], b2 = report[offset + 2];
        return new[]
        {
            (ushort)(b0 | ((b1 & 0x0F) << 8)),
            (ushort)((b1 >> 4) | (b2 << 4))
        };
    }

    /// <summary>Main stick of this controller (left stick for Joy-Con L / Pro, right stick for Joy-Con R).</summary>
    public static ushort[] ParsePrimaryStick(byte[] report, bool isLeft) =>
        ParseStick(report, isLeft ? LeftStickOffset : RightStickOffset);

    /// <summary>Second stick of a Pro Controller (the right stick when <paramref name="isLeft"/> is true).</summary>
    public static ushort[] ParseSecondaryStick(byte[] report, bool isLeft) =>
        ParseStick(report, isLeft ? RightStickOffset : LeftStickOffset);

    /// <summary>
    /// Decodes buttons into BetterJoy's 20-slot layout (see Joycon.Button). For a Joy-Con only its own half is
    /// filled; the paired half is merged by Joycon. A Pro Controller is handled with <paramref name="isLeft"/> = true.
    /// </summary>
    public static bool[] ParseButtons(byte[] report, bool isLeft, bool isPro)
    {
        var b = new bool[ButtonCount];
        byte own = report[3 + (isLeft ? 2 : 0)];
        byte shared = report[4];

        b[0] = (own & (isLeft ? 0x01 : 0x04)) != 0;   // DPAD_DOWN
        b[1] = (own & (isLeft ? 0x04 : 0x08)) != 0;   // DPAD_RIGHT
        b[3] = (own & 0x02) != 0;                      // DPAD_UP
        b[2] = (own & (isLeft ? 0x08 : 0x01)) != 0;   // DPAD_LEFT
        b[7] = (shared & 0x10) != 0;                   // HOME
        b[9] = (shared & 0x20) != 0;                   // CAPTURE
        b[6] = (shared & 0x01) != 0;                   // MINUS
        b[8] = (shared & 0x02) != 0;                   // PLUS
        b[10] = (shared & (isLeft ? 0x08 : 0x04)) != 0; // STICK
        b[11] = (own & 0x40) != 0;                     // SHOULDER_1 (L / R)
        b[12] = (own & 0x80) != 0;                     // SHOULDER_2 (ZL / ZR)
        b[5] = (own & 0x10) != 0;                      // SR
        b[4] = (own & 0x20) != 0;                      // SL

        if (isPro)
        {
            byte other = report[3 + (!isLeft ? 2 : 0)];
            b[13] = (other & (!isLeft ? 0x01 : 0x04)) != 0;  // B
            b[14] = (other & (!isLeft ? 0x04 : 0x08)) != 0;  // A
            b[16] = (other & 0x02) != 0;                     // X
            b[15] = (other & (isLeft ? 0x01 : 0x08)) != 0;   // Y
            b[17] = (shared & (!isLeft ? 0x08 : 0x04)) != 0; // STICK2
            b[18] = (other & 0x40) != 0;                     // SHOULDER2_1 (R)
            b[19] = (other & 0x80) != 0;                     // SHOULDER2_2 (ZR)
        }
        return b;
    }

    /// <summary>Battery level 0–4 (4 = full) and charging flag from report byte [2].</summary>
    public static (int Level, bool Charging) ParseBattery(byte[] report)
    {
        int nibble = (report[2] & 0xF0) >> 4;
        return (System.Math.Clamp(nibble >> 1, 0, 4), (nibble & 0x01) != 0);
    }

    /// <summary>Raw accelerometer and gyroscope values of IMU sample <paramref name="n"/> (0–2).</summary>
    public static void ParseImuSample(byte[] report, int n, short[] accel, short[] gyro)
    {
        int a = ImuStart + n * ImuSampleSize;
        accel[0] = ReadInt16(report, a);
        accel[1] = ReadInt16(report, a + 2);
        accel[2] = ReadInt16(report, a + 4);
        gyro[0] = ReadInt16(report, a + 6);
        gyro[1] = ReadInt16(report, a + 8);
        gyro[2] = ReadInt16(report, a + 10);
    }

    private static short ReadInt16(byte[] r, int i) => (short)(r[i] | ((r[i + 1] << 8) & 0xFF00));
}
