using System;
using BetterJoyForCemu.Controller;

namespace BetterJoy.Tests;

/// <summary>PlayStation IMU calibration parsing and output reports (rumble, light bar, player LEDs, CRC).</summary>
public static class SonyOutputTests
{
    private static void Put(byte[] b, int i, short v)
    {
        b[i] = (byte)(v & 0xFF);
        b[i + 1] = (byte)((v >> 8) & 0xFF);
    }

    /// <summary>A typical calibration block: ±8800 gyro limits at 540 °/s per side, accel ±8192 around 0.</summary>
    private static byte[] Calibration(bool ds4Bluetooth, short accelXPlus = 8292, short accelXMinus = -8092)
    {
        var b = new byte[41];
        b[0] = 0x05;
        Put(b, 1, 10); Put(b, 3, -5); Put(b, 5, 0);            // gyro bias pitch, yaw, roll
        if (ds4Bluetooth)
        {
            Put(b, 7, 8800); Put(b, 9, 8800); Put(b, 11, 8800);       // plus: pitch, yaw, roll
            Put(b, 13, -8800); Put(b, 15, -8800); Put(b, 17, -8800);  // minus: pitch, yaw, roll
        }
        else
        {
            Put(b, 7, 8800); Put(b, 9, -8800);                        // pitch plus / minus
            Put(b, 11, 8800); Put(b, 13, -8800);                      // yaw
            Put(b, 15, 8800); Put(b, 17, -8800);                      // roll
        }
        Put(b, 19, 540); Put(b, 21, 540);                             // speed plus / minus
        Put(b, 23, accelXPlus); Put(b, 25, accelXMinus);              // accel X (bias +100)
        Put(b, 27, 8192); Put(b, 29, -8192);
        Put(b, 31, 8192); Put(b, 33, -8192);
        return b;
    }

    [Test]
    public static void Calibration_DualSense_ScalesGyroAndRemovesAccelBias()
    {
        SonyCalibration cal = SonyCalibration.Parse(SonyModel.DualSense, bluetooth: false, Calibration(false));
        Assert.NotNull(cal, "parsed");
        Assert.False(cal.IsDefault, "not default");
        // 1080 / (|8800-10| + |-8800-10|) ≈ 0.06136 °/s per count → 1000 counts ≈ 61.4 °/s
        Assert.Near(61.36, cal.GyroDps(0, 1000), 0.05, "gyro pitch");
        // accel X: bias 100, 2 g per 16384 counts → raw 8292 = +1 g, raw 100 = 0 g
        Assert.Near(1.0, cal.AccelG(0, 8292), 0.001, "accel +1 g");
        Assert.Near(0.0, cal.AccelG(0, 100), 0.001, "accel bias removed");
    }

    [Test]
    public static void Calibration_Ds4Bluetooth_UsesItsOwnOrder()
    {
        SonyCalibration bt = SonyCalibration.Parse(SonyModel.DualShock4, bluetooth: true, Calibration(ds4Bluetooth: true));
        Assert.NotNull(bt, "DS4 Bluetooth layout parsed");
        Assert.Near(61.36, bt.GyroDps(1, 1000), 0.05, "same result as the USB layout");

        // The DS4 Bluetooth block read with the USB order would pair plus with plus: rejected, not misused.
        Assert.Null(SonyCalibration.Parse(SonyModel.DualShock4, bluetooth: false, Calibration(ds4Bluetooth: true)),
            "wrong layout is rejected");
    }

    [Test]
    public static void Calibration_ImplausibleOrMissing_FallsBackToNull()
    {
        Assert.Null(SonyCalibration.Parse(SonyModel.DualSense, false, new byte[41]), "all zero");
        Assert.Null(SonyCalibration.Parse(SonyModel.DualSense, false, new byte[10]), "too short");
        Assert.Null(SonyCalibration.Parse(SonyModel.DualSense, false, Calibration(false, accelXPlus: 100, accelXMinus: 50)),
            "accel range far from ±1 g");
        Assert.True(SonyCalibration.Default.IsDefault, "default available");
    }

    [Test]
    public static void Calibration_FeatureReportPerModel()
    {
        Assert.Equal(((byte)0x05, 41), SonyCalibration.FeatureReport(SonyModel.DualSense, false), "DualSense USB");
        Assert.Equal(((byte)0x05, 41), SonyCalibration.FeatureReport(SonyModel.DualSense, true), "DualSense BT");
        Assert.Equal(((byte)0x02, 37), SonyCalibration.FeatureReport(SonyModel.DualShock4, false), "DS4 USB");
        Assert.Equal(((byte)0x05, 41), SonyCalibration.FeatureReport(SonyModel.DualShock4, true), "DS4 BT");
    }

    private static readonly SonyOutputState State = new(StrongMotor: 200, WeakMotor: 50, Red: 1, Green: 2, Blue: 3, Player: 2);

    [Test]
    public static void Output_DualSenseUsb()
    {
        byte[] r = SonyOutputReport.Build(SonyModel.DualSense, bluetooth: false, 0, State);
        Assert.Equal(48, r.Length, "length");
        Assert.Equal((byte)0x02, r[0], "report id");
        Assert.Equal((byte)50, r[1 + 2], "right (weak) motor");
        Assert.Equal((byte)200, r[1 + 3], "left (strong) motor");
        Assert.Equal((byte)0x0A, r[1 + 43], "player 2 LEDs");
        Assert.SequenceEqual(new byte[] { 1, 2, 3 }, new[] { r[1 + 44], r[1 + 45], r[1 + 46] }, "light bar");
    }

    [Test]
    public static void Output_DualSenseBluetooth_HasSequenceAndValidCrc()
    {
        byte[] r = SonyOutputReport.Build(SonyModel.DualSense, bluetooth: true, 5, State);
        Assert.Equal(78, r.Length, "length");
        Assert.Equal((byte)0x31, r[0], "report id");
        Assert.Equal((byte)0x50, r[1], "sequence in high nibble");
        Assert.Equal((byte)200, r[3 + 3], "strong motor at common offset 3");
        Assert.True(SonyOutputReport.HasValidCrc(r), "CRC");
        r[10] ^= 0xFF;
        Assert.False(SonyOutputReport.HasValidCrc(r), "a changed byte breaks the CRC");
    }

    [Test]
    public static void Output_Ds4UsbAndBluetooth()
    {
        byte[] usb = SonyOutputReport.Build(SonyModel.DualShock4, bluetooth: false, 0, State);
        Assert.Equal(32, usb.Length, "USB length");
        Assert.Equal((byte)0x05, usb[0], "USB id");
        Assert.Equal((byte)0x03, usb[1], "motor + LED flags");
        Assert.Equal((byte)50, usb[4], "weak motor");
        Assert.Equal((byte)200, usb[5], "strong motor");
        Assert.SequenceEqual(new byte[] { 1, 2, 3 }, new[] { usb[6], usb[7], usb[8] }, "light bar");

        byte[] bt = SonyOutputReport.Build(SonyModel.DualShock4, bluetooth: true, 0, State);
        Assert.Equal(78, bt.Length, "BT length");
        Assert.Equal((byte)0x11, bt[0], "BT id");
        Assert.Equal((byte)0xC0, bt[1], "HID + CRC flags");
        Assert.Equal((byte)200, bt[3 + 4], "strong motor at common offset 3");
        Assert.True(SonyOutputReport.HasValidCrc(bt), "CRC");
    }

    [Test]
    public static void PlayerLedsAndColours()
    {
        Assert.Equal((byte)0x04, SonyOutputReport.PlayerLeds(1), "player 1: centre LED");
        Assert.Equal((byte)0x1B, SonyOutputReport.PlayerLeds(4), "player 4");
        Assert.Equal((byte)0x00, SonyOutputReport.PlayerLeds(9), "unknown: off");
        Assert.Equal(((byte)0, (byte)0, (byte)200), SonyOutputReport.PlayerColor(1), "player 1 blue");
    }
}
