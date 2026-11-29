using BetterJoyForCemu;
using BetterJoyForCemu.Controller;

namespace BetterJoy.Tests;

/// <summary>PlayStation report decoding (DualSense, DualShock 4) and the Xbox battery scale.</summary>
public static class SonyTests
{
    private static void PutInt16(byte[] r, int i, short v)
    {
        r[i] = (byte)(v & 0xFF);
        r[i + 1] = (byte)((v >> 8) & 0xFF);
    }

    /// <summary>Builds a full DualSense state block at <paramref name="o"/> (1 = USB, 2 = Bluetooth 0x31).</summary>
    private static byte[] DualSenseReport(byte id, int o)
    {
        var r = new byte[78];
        r[0] = id;
        r[o] = 10; r[o + 1] = 20; r[o + 2] = 200; r[o + 3] = 250;   // sticks
        r[o + 4] = 77; r[o + 5] = 255;                               // L2, R2
        r[o + 7] = 0x02 | 0x20;                                      // hat East + Cross
        r[o + 8] = 0x01 | 0x10;                                      // L1 + Create
        r[o + 9] = 0x01 | 0x04;                                      // PS + Mute
        PutInt16(r, o + 15, 1638);                                   // gyro X = 100 dps
        PutInt16(r, o + 21, -8192);                                  // accel X = -1 g
        r[o + 52] = 0x13;                                            // charging, level 3 (~35%)
        return r;
    }

    [Test]
    public static void DualSense_Usb_FullReport()
    {
        SonyState s = SonyReportParser.Parse(SonyModel.DualSense, DualSenseReport(0x01, 1), 64);
        Assert.NotNull(s, "parsed");
        Assert.Equal((byte)10, s.LeftX, "LX");
        Assert.Equal((byte)250, s.RightY, "RY");
        Assert.Equal((byte)255, s.R2, "R2");
        Assert.Equal(DpadDirection.East, s.Dpad, "D-pad");
        Assert.True(s.Cross && s.L1 && s.Share && s.PS && s.Mute, "Cross, L1, Create, PS, Mute");
        Assert.False(s.Circle || s.R1 || s.Options, "others released");
        Assert.True(s.HasMotion, "motion");
        Assert.Near(100.0, s.GyroX / SonyReportParser.GyroCountsPerDps, 0.1, "gyro X dps");
        Assert.Near(-1.0, s.AccelX / SonyReportParser.AccelCountsPerG, 0.001, "accel X g");
        Assert.Equal(35, s.BatteryPercent, "battery %");
        Assert.True(s.Charging, "charging");
    }

    [Test]
    public static void DualSense_Bluetooth_FullReportIsShiftedByOne()
    {
        SonyState s = SonyReportParser.Parse(SonyModel.DualSense, DualSenseReport(0x31, 2), 78);
        Assert.NotNull(s, "parsed");
        Assert.Equal((byte)20, s.LeftY, "LY");
        Assert.True(s.Cross, "Cross");
        Assert.Equal(35, s.BatteryPercent, "battery");
    }

    [Test]
    public static void Bluetooth_ReducedReport_HasButtonsButNoMotion()
    {
        var r = new byte[10];
        r[0] = 0x01;
        r[1] = 128; r[2] = 128; r[3] = 128; r[4] = 128;
        r[5] = 0x08 | 0x80;   // hat neutral + Triangle
        r[6] = 0x20;          // Options
        r[8] = 50; r[9] = 60; // L2, R2
        SonyState s = SonyReportParser.Parse(SonyModel.DualShock4, r, r.Length);
        Assert.NotNull(s, "parsed");
        Assert.True(s.Triangle && s.Options, "Triangle, Options");
        Assert.Equal(DpadDirection.None, s.Dpad, "hat 8 = neutral");
        Assert.Equal((byte)60, s.R2, "R2");
        Assert.False(s.HasMotion, "no motion in reduced report");
        Assert.Equal(-1, s.BatteryPercent, "battery unknown");
    }

    [Test]
    public static void DualShock4_Usb_FullReport()
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[1] = 0; r[2] = 255; r[3] = 128; r[4] = 128;
        r[5] = 0x06 | 0x40;   // hat West + Circle
        r[6] = 0x02 | 0x80;   // R1 + R3
        r[7] = 0x02;          // touchpad click
        r[8] = 11; r[9] = 22; // L2, R2
        PutInt16(r, 1 + 16, -1638);   // gyro Z = -100 dps
        PutInt16(r, 1 + 22, 8192);    // accel Z = 1 g
        r[1 + 29] = 0x04;              // on battery, level 4/8 = 50%
        SonyState s = SonyReportParser.Parse(SonyModel.DualShock4, r, r.Length);
        Assert.NotNull(s, "parsed");
        Assert.Equal(DpadDirection.West, s.Dpad, "D-pad");
        Assert.True(s.Circle && s.R1 && s.R3 && s.Touchpad, "Circle, R1, R3, touchpad");
        Assert.Equal((byte)11, s.L2, "L2");
        Assert.Near(-100.0, s.GyroZ / SonyReportParser.GyroCountsPerDps, 0.1, "gyro Z");
        Assert.Near(1.0, s.AccelZ / SonyReportParser.AccelCountsPerG, 0.001, "accel Z");
        Assert.Equal(50, s.BatteryPercent, "battery");
        Assert.False(s.Charging, "not charging");
    }

    [Test]
    public static void UnknownReports_AreIgnored()
    {
        Assert.Null(SonyReportParser.Parse(SonyModel.DualSense, new byte[] { 0x05, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, 10), "feature-like id");
        Assert.Null(SonyReportParser.Parse(SonyModel.DualSense, new byte[4], 4), "too short");
        Assert.Null(SonyReportParser.Parse(SonyModel.DualSense, null, 0), "null");
    }

    [Test]
    public static void Models_ByVendorAndProduct()
    {
        Assert.Equal(SonyModel.DualSense, SonyReportParser.ModelFor(0x054C, 0x0CE6));
        Assert.Equal(SonyModel.DualSense, SonyReportParser.ModelFor(0x054C, 0x0DF2), "Edge");
        Assert.Equal(SonyModel.DualShock4, SonyReportParser.ModelFor(0x054C, 0x09CC));
        Assert.Null(SonyReportParser.ModelFor(0x057E, 0x2009), "Nintendo is not Sony");
    }

    [Test]
    public static void BatteryLevels_ForAlerts()
    {
        Assert.Equal(0, SonyReportParser.ToBatteryLevel(5), "5% critical");
        Assert.Equal(1, SonyReportParser.ToBatteryLevel(25), "25% low");
        Assert.Equal(3, SonyReportParser.ToBatteryLevel(75), "75%");
        Assert.Equal(4, SonyReportParser.ToBatteryLevel(-1), "unknown never alerts");
        Assert.Equal(1, XboxMonitor.ToLevel(1), "XInput low");
        Assert.Equal(4, XboxMonitor.ToLevel(3), "XInput full");
    }

    [Test]
    public static void StickToXInputAxis()
    {
        Assert.Equal((short)0, SonyController.ToAxis(128), "centre");
        Assert.Equal((short)-32768, SonyController.ToAxis(0), "min");
        Assert.Equal((short)32767, SonyController.ToAxis(255), "max");
    }
}
