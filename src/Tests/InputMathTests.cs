using BetterJoyForCemu;
using BetterJoyForCemu.Controller;

namespace BetterJoy.Tests;

/// <summary>Stick calibration/deadzone, XInput/DS4 value casting, IMU parsing and D-pad mapping.</summary>
public static class InputMathTests
{
    // cal layout: [xMaxAboveCenter, yMaxAboveCenter, xCenter, yCenter, xMinBelowCenter, yMinBelowCenter]
    private static readonly ushort[] Cal = { 0x600, 0x600, 0x800, 0x800, 0x600, 0x600 };

    [Test]
    public static void CenterSticks_InsideDeadzone_ReturnsZero()
    {
        float[] s = Joycon.CenterSticks(new ushort[] { 0x800 + 50, 0x800 - 50 }, Cal, 200);
        Assert.SequenceEqual(new[] { 0f, 0f }, s);
    }

    [Test]
    public static void CenterSticks_FullRight_IsOne()
    {
        float[] s = Joycon.CenterSticks(new ushort[] { 0x800 + 0x600, 0x800 }, Cal, 200);
        Assert.Near(1.0, s[0], 1e-4, "x");
        Assert.Near(0.0, s[1], 1e-4, "y");
    }

    [Test]
    public static void CenterSticks_FullDown_IsMinusOne()
    {
        float[] s = Joycon.CenterSticks(new ushort[] { 0x800, 0x800 - 0x600 }, Cal, 200);
        Assert.Near(-1.0, s[1], 1e-4, "y");
    }

    [Test]
    public static void CenterSticks_BeyondCalibration_IsClampedTo1_2()
    {
        float[] s = Joycon.CenterSticks(new ushort[] { 0xFFF, 0x800 }, Cal, 0);
        Assert.Near(1.2, s[0], 1e-4, "x");
    }

    [Test]
    public static void CenterSticks_ZeroCalibrationDivisor_DoesNotDivideByZero()
    {
        float[] s = Joycon.CenterSticks(new ushort[] { 0xA00, 0x800 }, new ushort[] { 0, 0, 0x800, 0x800, 0, 0 }, 0);
        Assert.Equal(0f, s[0], "x");
    }

    [Test]
    public static void CastStickValue_MapsToXInputRange()
    {
        Assert.Equal((short)32767, Joycon.CastStickValue(1f), "+1");
        Assert.Equal((short)-32768, Joycon.CastStickValue(-1f), "-1");
        Assert.Equal((short)0, Joycon.CastStickValue(0f), "0");
        Assert.Equal((short)32767, Joycon.CastStickValue(1.2f), "clamped +1.2");
    }

    [Test]
    public static void CastStickValueByte_MapsToDs4Range()
    {
        Assert.Equal((byte)127, Joycon.CastStickValueByte(0f), "0");
        Assert.Equal((byte)0, Joycon.CastStickValueByte(1f), "+1 (inverted axis)");
        Assert.Equal((byte)255, Joycon.CastStickValueByte(-1f), "-1");
    }

    [Test]
    public static void ReadImuTriple_ParsesLittleEndianSigned()
    {
        var dst = new short[3];
        Joycon.ReadImuTriple(new byte[] { 0x01, 0x00, 0xFF, 0xFF, 0x00, 0x80 }, dst);
        Assert.SequenceEqual(new short[] { 1, -1, short.MinValue }, dst);
    }

    [Test]
    public static void ReadImuTriple_ShortBuffer_LeavesTargetUntouched()
    {
        var dst = new short[] { 7, 7, 7 };
        Joycon.ReadImuTriple(new byte[] { 1, 2 }, dst);
        Assert.SequenceEqual(new short[] { 7, 7, 7 }, dst);
    }

    [Test]
    public static void ComputeDpad_CoversAllDirections()
    {
        Assert.Equal(DpadDirection.None, Joycon.ComputeDpad(false, false, false, false));
        Assert.Equal(DpadDirection.North, Joycon.ComputeDpad(true, false, false, false));
        Assert.Equal(DpadDirection.Northeast, Joycon.ComputeDpad(true, false, false, true));
        Assert.Equal(DpadDirection.Northwest, Joycon.ComputeDpad(true, false, true, false));
        Assert.Equal(DpadDirection.South, Joycon.ComputeDpad(false, true, false, false));
        Assert.Equal(DpadDirection.Southeast, Joycon.ComputeDpad(false, true, false, true));
        Assert.Equal(DpadDirection.Southwest, Joycon.ComputeDpad(false, true, true, false));
        Assert.Equal(DpadDirection.East, Joycon.ComputeDpad(false, false, false, true));
        Assert.Equal(DpadDirection.West, Joycon.ComputeDpad(false, false, true, false));
    }
}
