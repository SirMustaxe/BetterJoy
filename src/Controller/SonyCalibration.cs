using System;

namespace BetterJoyForCemu.Controller;

/// <summary>
/// Per-controller IMU calibration of a DualShock 4 / DualSense, read from its calibration feature report
/// (DualSense 0x05; DS4 0x02 over USB, 0x05 over Bluetooth). Layout and maths follow the Linux hid-playstation
/// driver: gyro °/s = (raw − bias) · (speed⁺ + speed⁻) / (|plus − bias| + |minus − bias|),
/// accel g = (raw − bias) · 2 / (plus − minus) with bias = plus − (plus − minus) / 2.
/// </summary>
public sealed class SonyCalibration
{
    private readonly (float Bias, float Scale)[] _gyro;   // scale: degrees per second per raw count
    private readonly (float Bias, float Scale)[] _accel;  // scale: g per raw count

    private SonyCalibration((float, float)[] gyro, (float, float)[] accel)
    {
        _gyro = gyro;
        _accel = accel;
    }

    /// <summary>Factory scale used when no (valid) calibration report is available.</summary>
    public static SonyCalibration Default { get; } = new(
        new[] { (0f, 1f / SonyReportParser.GyroCountsPerDps), (0f, 1f / SonyReportParser.GyroCountsPerDps), (0f, 1f / SonyReportParser.GyroCountsPerDps) },
        new[] { (0f, 1f / SonyReportParser.AccelCountsPerG), (0f, 1f / SonyReportParser.AccelCountsPerG), (0f, 1f / SonyReportParser.AccelCountsPerG) });

    public bool IsDefault => ReferenceEquals(this, Default);

    /// <summary>Gyro axis 0..2 (pitch, yaw, roll) in degrees per second.</summary>
    public float GyroDps(int axis, short raw) => (raw - _gyro[axis].Bias) * _gyro[axis].Scale;

    /// <summary>Accelerometer axis 0..2 (X, Y, Z) in g.</summary>
    public float AccelG(int axis, short raw) => (raw - _accel[axis].Bias) * _accel[axis].Scale;

    /// <summary>Report ID and length of the calibration feature report for this controller and connection.</summary>
    public static (byte Id, int Length) FeatureReport(SonyModel model, bool bluetooth) =>
        model == SonyModel.DualShock4 && !bluetooth ? ((byte)0x02, 37) : ((byte)0x05, 41);

    /// <summary>
    /// Parses a calibration feature report; returns null when it is missing or implausible (the caller then
    /// keeps <see cref="Default"/>). DS4 over Bluetooth orders the gyro limits plus/plus/plus/minus/minus/minus.
    /// </summary>
    public static SonyCalibration Parse(SonyModel model, bool bluetooth, byte[] buf)
    {
        if (buf == null || buf.Length < 35) return null;

        short pitchBias = I16(buf, 1), yawBias = I16(buf, 3), rollBias = I16(buf, 5);
        short pitchPlus, pitchMinus, yawPlus, yawMinus, rollPlus, rollMinus;
        if (model == SonyModel.DualShock4 && bluetooth)
        {
            pitchPlus = I16(buf, 7); yawPlus = I16(buf, 9); rollPlus = I16(buf, 11);
            pitchMinus = I16(buf, 13); yawMinus = I16(buf, 15); rollMinus = I16(buf, 17);
        }
        else
        {
            pitchPlus = I16(buf, 7); pitchMinus = I16(buf, 9);
            yawPlus = I16(buf, 11); yawMinus = I16(buf, 13);
            rollPlus = I16(buf, 15); rollMinus = I16(buf, 17);
        }
        int speed2x = I16(buf, 19) + I16(buf, 21);

        var gyro = new[]
        {
            GyroAxis(pitchBias, pitchPlus, pitchMinus, speed2x),
            GyroAxis(yawBias, yawPlus, yawMinus, speed2x),
            GyroAxis(rollBias, rollPlus, rollMinus, speed2x)
        };
        var accel = new[]
        {
            AccelAxis(I16(buf, 23), I16(buf, 25)),
            AccelAxis(I16(buf, 27), I16(buf, 29)),
            AccelAxis(I16(buf, 31), I16(buf, 33))
        };
        if (Array.Exists(gyro, a => a == null) || Array.Exists(accel, a => a == null)) return null;

        return new SonyCalibration(
            Array.ConvertAll(gyro, a => a.Value),
            Array.ConvertAll(accel, a => a.Value));
    }

    /// <summary>
    /// Plausible gyro scale is within ±50% of the factory value and the limits sit on both sides of the bias;
    /// anything else is a bad report.
    /// </summary>
    private static (float, float)? GyroAxis(short bias, short plus, short minus, int speed2x)
    {
        // The "+" limit must lie above the bias and the "-" limit below it; otherwise the block was read with the
        // wrong layout (or the clone reports garbage) and using it would skew the gyro.
        if (plus <= bias || minus >= bias || speed2x <= 0) return null;
        int denom = Math.Abs(plus - bias) + Math.Abs(minus - bias);
        // Firmware already removes the gyro bias (Linux uses 0 here too); applying it again adds drift.
        float scale = (float)speed2x / denom;
        float factory = 1f / SonyReportParser.GyroCountsPerDps;
        return scale > factory * 0.5f && scale < factory * 1.5f ? (0f, scale) : null;
    }

    private static (float, float)? AccelAxis(short plus, short minus)
    {
        int range2g = plus - minus;
        if (range2g <= 0) return null;
        float scale = 2f / range2g;
        float factory = 1f / SonyReportParser.AccelCountsPerG;
        if (scale < factory * 0.5f || scale > factory * 1.5f) return null;
        return (plus - range2g / 2f, scale);
    }

    private static short I16(byte[] b, int i) => (short)(b[i] | (b[i + 1] << 8));
}
