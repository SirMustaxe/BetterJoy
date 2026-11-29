using BetterJoyForCemu;
using BetterJoyForCemu.Controller;

namespace BetterJoy.Tests;

/// <summary>Decoding of Switch input reports 0x30 (full, with IMU) and 0x21 (subcommand reply).</summary>
public static class ReportParserTests
{
    private const int ReportLength = 49;

    private static byte[] NewReport(byte id)
    {
        var r = new byte[ReportLength];
        r[0] = id;
        return r;
    }

    /// <summary>Packs a 12-bit X/Y pair the way the controller does.</summary>
    private static void PutStick(byte[] r, int offset, int x, int y)
    {
        r[offset] = (byte)(x & 0xFF);
        r[offset + 1] = (byte)(((x >> 8) & 0x0F) | ((y & 0x0F) << 4));
        r[offset + 2] = (byte)(y >> 4);
    }

    [Test]
    public static void Stick_RoundTrips12BitValues()
    {
        byte[] r = NewReport(0x30);
        PutStick(r, 6, 0x123, 0xABC);
        PutStick(r, 9, 0xFFF, 0x000);
        Assert.SequenceEqual(new ushort[] { 0x123, 0xABC }, SwitchReportParser.ParseStick(r, 6), "left");
        Assert.SequenceEqual(new ushort[] { 0xFFF, 0x000 }, SwitchReportParser.ParseStick(r, 9), "right");
    }

    [Test]
    public static void Stick_PrimaryAndSecondaryFollowSide()
    {
        byte[] r = NewReport(0x30);
        PutStick(r, 6, 100, 200);
        PutStick(r, 9, 300, 400);
        Assert.SequenceEqual(new ushort[] { 100, 200 }, SwitchReportParser.ParsePrimaryStick(r, isLeft: true), "Pro/left primary = left stick");
        Assert.SequenceEqual(new ushort[] { 300, 400 }, SwitchReportParser.ParseSecondaryStick(r, isLeft: true), "Pro secondary = right stick");
        Assert.SequenceEqual(new ushort[] { 300, 400 }, SwitchReportParser.ParsePrimaryStick(r, isLeft: false), "Joy-Con R primary = right stick");
    }

    [Test]
    public static void Buttons_ProControllerFaceButtons()
    {
        byte[] r = NewReport(0x30);
        r[3] = 0x01 | 0x08 | 0x80; // right byte: Y, A, ZR
        r[4] = 0x02 | 0x10;        // shared: Plus, Home
        r[5] = 0x02 | 0x40;        // left byte: D-pad up, L
        bool[] b = SwitchReportParser.ParseButtons(r, isLeft: true, isPro: true);

        Assert.True(b[(int)Joycon.Button.Y], "Y");
        Assert.True(b[(int)Joycon.Button.A], "A");
        Assert.True(b[(int)Joycon.Button.SHOULDER2_2], "ZR");
        Assert.True(b[(int)Joycon.Button.PLUS], "Plus");
        Assert.True(b[(int)Joycon.Button.HOME], "Home");
        Assert.True(b[(int)Joycon.Button.DPAD_UP], "Up");
        Assert.True(b[(int)Joycon.Button.SHOULDER_1], "L");
        Assert.False(b[(int)Joycon.Button.B], "B not pressed");
        Assert.False(b[(int)Joycon.Button.X], "X not pressed");
        Assert.False(b[(int)Joycon.Button.CAPTURE], "Capture not pressed");
    }

    [Test]
    public static void Buttons_NoBitsMeansNothingPressed()
    {
        bool[] b = SwitchReportParser.ParseButtons(NewReport(0x30), isLeft: true, isPro: true);
        Assert.False(System.Array.Exists(b, x => x), "all released");
        Assert.Equal(SwitchReportParser.ButtonCount, b.Length);
    }

    [Test]
    public static void Buttons_RightJoyConUsesItsOwnByte()
    {
        byte[] r = NewReport(0x21);
        r[3] = 0x10 | 0x20; // right Joy-Con SR + SL
        r[4] = 0x04;        // right stick click
        bool[] b = SwitchReportParser.ParseButtons(r, isLeft: false, isPro: false);
        Assert.True(b[(int)Joycon.Button.SR], "SR");
        Assert.True(b[(int)Joycon.Button.SL], "SL");
        Assert.True(b[(int)Joycon.Button.STICK], "stick click");
        Assert.False(b[(int)Joycon.Button.A], "Joy-Con alone: face buttons of the other half stay empty");
    }

    [Test]
    public static void Battery_LevelsAndCharging()
    {
        byte[] r = NewReport(0x30);
        r[2] = 0x90; // nibble 9 = level 4 (full) + charging
        Assert.Equal((4, true), SwitchReportParser.ParseBattery(r), "full, charging");
        r[2] = 0x20; // nibble 2 = level 1 (low)
        Assert.Equal((1, false), SwitchReportParser.ParseBattery(r), "low");
        r[2] = 0x00;
        Assert.Equal((0, false), SwitchReportParser.ParseBattery(r), "empty");
    }

    [Test]
    public static void Imu_ThreeSamplesAtTwelveByteStride()
    {
        byte[] r = NewReport(0x30);
        // sample 2: accel X = -2 (0xFFFE), gyro Z = 0x1234
        int s2 = 13 + 2 * 12;
        r[s2] = 0xFE; r[s2 + 1] = 0xFF;
        r[s2 + 10] = 0x34; r[s2 + 11] = 0x12;
        var acc = new short[3];
        var gyr = new short[3];
        SwitchReportParser.ParseImuSample(r, 2, acc, gyr);
        Assert.Equal((short)-2, acc[0], "accel X");
        Assert.Equal((short)0x1234, gyr[2], "gyro Z");
    }

    [Test]
    public static void ReportIds()
    {
        Assert.True(SwitchReportParser.HasStandardHeader(0x30));
        Assert.True(SwitchReportParser.HasStandardHeader(0x21));
        Assert.False(SwitchReportParser.HasStandardHeader(0x3F), "0x3F is the simple HID report");
        Assert.True(SwitchReportParser.HasImu(0x30));
        Assert.False(SwitchReportParser.HasImu(0x21), "subcommand replies carry no IMU data");
    }
}
