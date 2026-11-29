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

/// <summary>Stick/IMU calibration: SPI factory data, user calibration and IMU value scaling.</summary>
public partial class Joycon
{
    public void ApplyCalibration(ControllerCalibration cal)
    {
        if (cal == null) return;
        if (cal.HasStickLeft && cal.StickLeftCal?.Length == 6)
        {
            Array.Copy(cal.StickLeftCal, stick_cal, 6);
        }
        deadzone = cal.DeadzoneLeft;
        if (cal.HasStickRight && cal.StickRightCal?.Length == 6)
        {
            Array.Copy(cal.StickRightCal, stick2_cal, 6);
        }
        deadzone2 = cal.DeadzoneRight;
        if (cal.HasImuBias && cal.ImuBias?.Length == 6)
        {
            activeData = (float[])cal.ImuBias.Clone();
            _useCustomImuBias = true;
        }
    }

    public void ResetCalibrationToFactory()
    {
        _useCustomImuBias = false;
        ProfileManager.DeleteCalibration(serial_number);
        if (handle != IntPtr.Zero && state > state_.DROPPED)
        {
            lock (_hidLock)
            {
                dump_calibration_data_unsafe();
            }
        }
    }

    private void ExtractIMUValues(byte[] reportBuf, int n = 0)
    {
        if (isSnes) return;

        SwitchReportParser.ParseImuSample(reportBuf, n, acc_r, gyr_r);

        if (_useCustomImuBias || (form != null && form.allowCalibration))
        {
            float sgn = isLeft ? 1f : -1f;
            acc_g.X = (acc_r[0] - activeData[3]) * (1f / acc_sen[0]) * 4f;
            gyr_g.X = (gyr_r[0] - activeData[0]) * (816f / gyr_sen[0]);
            acc_g.Y = sgn * (acc_r[1] - activeData[4]) * (1f / acc_sen[1]) * 4f;
            gyr_g.Y = -sgn * (gyr_r[1] - activeData[1]) * (816f / gyr_sen[1]);
            acc_g.Z = sgn * (acc_r[2] - activeData[5]) * (1f / acc_sen[2]) * 4f;
            gyr_g.Z = -sgn * (gyr_r[2] - activeData[2]) * (816f / gyr_sen[2]);

            if (form.calibrate)
            {
                form.xA.Add(acc_r[0]); form.xG.Add(gyr_r[0]);
                form.yA.Add(acc_r[1]); form.yG.Add(gyr_r[1]);
                form.zA.Add(acc_r[2]); form.zG.Add(gyr_r[2]);
            }
        }
        else
        {
            short[] offset = isPro ? pro_hor_offset : (isLeft ? left_hor_offset : right_hor_offset);
            int sgn = isLeft ? 1 : -1;

            float accDen0 = Math.Abs(acc_sensiti[0] - acc_neutral[0]) >= 100 ? (acc_sensiti[0] - acc_neutral[0]) : acc_sen[0];
            float accDen1 = Math.Abs(acc_sensiti[1] - acc_neutral[1]) >= 100 ? (acc_sensiti[1] - acc_neutral[1]) : acc_sen[1];
            float accDen2 = Math.Abs(acc_sensiti[2] - acc_neutral[2]) >= 100 ? (acc_sensiti[2] - acc_neutral[2]) : acc_sen[2];

            float gyrDen0 = Math.Abs(gyr_sensiti[0] - gyr_neutral[0]) >= 100 ? (gyr_sensiti[0] - gyr_neutral[0]) : gyr_sen[0];
            float gyrDen1 = Math.Abs(gyr_sensiti[1] - gyr_neutral[1]) >= 100 ? (gyr_sensiti[1] - gyr_neutral[1]) : gyr_sen[1];
            float gyrDen2 = Math.Abs(gyr_sensiti[2] - gyr_neutral[2]) >= 100 ? (gyr_sensiti[2] - gyr_neutral[2]) : gyr_sen[2];

            acc_g.X = (acc_r[0] - offset[0]) * (4f / accDen0);
            gyr_g.X = (gyr_r[0] - gyr_neutral[0]) * (816f / gyrDen0);
            acc_g.Y = sgn * (acc_r[1] - offset[1]) * (4f / accDen1);
            gyr_g.Y = -sgn * (gyr_r[1] - gyr_neutral[1]) * (816f / gyrDen1);
            acc_g.Z = sgn * (acc_r[2] - offset[2]) * (4f / accDen2);
            gyr_g.Z = -sgn * (gyr_r[2] - gyr_neutral[2]) * (816f / gyrDen2);
        }

        if (other == null && !isPro)
        {
            if (isLeft)
            {
                acc_g.X = -acc_g.X;
                acc_g.Y = -acc_g.Y;
                gyr_g.X = -gyr_g.X;
            }
            else
            {
                gyr_g.Y = -gyr_g.Y;
            }
            (acc_g.X, acc_g.Y) = (acc_g.Y, -acc_g.X);
            (gyr_g.X, gyr_g.Y) = (gyr_g.Y, gyr_g.X);
        }

        const float degToRad = 0.0174533f;
        AHRS.Update(gyr_g.X * degToRad, gyr_g.Y * degToRad, gyr_g.Z * degToRad, acc_g.X, acc_g.Y, acc_g.Z);
    }

    private void LoadDefaultCalibrationFromSettings()
    {
        short[] ParseShorts(string key, short[] fallback)
        {
            try
            {
                return AppSettings.GetString(key).Split(',').Select(s => short.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
            }
            catch
            {
                return fallback;
            }
        }

        ushort[] ParseHexUShorts(string key, ushort[] fallback)
        {
            try
            {
                return AppSettings.GetString(key).Split(',').Select(s =>
                {
                    string t = s.Trim();
                    return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? ushort.Parse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                        : ushort.Parse(t, CultureInfo.InvariantCulture);
                }).ToArray();
            }
            catch
            {
                return fallback;
            }
        }

        short[] accDef = ParseShorts("acc_sensiti", new short[] { 16384, 16384, 16384 });
        short[] gyrDef = ParseShorts("gyr_sensiti", new short[] { 18642, 18642, 18642 });
        Array.Copy(accDef, acc_sensiti, Math.Min(3, accDef.Length));
        Array.Copy(gyrDef, gyr_sensiti, Math.Min(3, gyrDef.Length));
        Array.Clear(acc_neutral, 0, 3);
        Array.Clear(gyr_neutral, 0, 3);

        ushort[] calDef = { 0x780, 0x780, 0x780, 0x830, 0x780, 0x780 };
        ushort[] s1 = ParseHexUShorts("stick_cal", calDef);
        Array.Copy(s1, stick_cal, Math.Min(6, s1.Length));
        deadzone = AppSettings.GetUShort("deadzone", 200);

        ushort[] s2 = ParseHexUShorts("stick2_cal", calDef);
        Array.Copy(s2, stick2_cal, Math.Min(6, s2.Length));
        deadzone2 = AppSettings.GetUShort("deadzone2", 200);
    }

    private static bool IsAllSameByte(byte[] data, byte val)
    {
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != val) return false;
        }
        return true;
    }

    private void dump_calibration_data_unsafe()
    {
        if (isSnes || thirdParty)
        {
            LoadDefaultCalibrationFromSettings();
            return;
        }

        HIDapi.hid_set_nonblocking(handle, 0);

        bool spiOk = TryReadSPI(0x80, (byte)(isLeft ? 0x12 : 0x1D), 9u, out byte[] buf);
        bool hasUserCal = spiOk && !IsAllSameByte(buf, 0xFF) && !IsAllSameByte(buf, 0x00);
        if (hasUserCal)
        {
            form?.AppendTextBox(Loc.Pick("A usar a calibração dos analógicos do utilizador.\r\n", "Using user stick calibration data.\r\n"));
        }
        else
        {
            spiOk = TryReadSPI(0x60, (byte)(isLeft ? 0x3D : 0x46), 9u, out buf);
            if (!spiOk || IsAllSameByte(buf, 0xFF) || IsAllSameByte(buf, 0x00))
            {
                form?.AppendTextBox(Loc.Pick("Calibração SPI indisponível; a usar calibração padrão segura.\r\n", "SPI calibration unavailable; using safe default calibration.\r\n"));
                LoadDefaultCalibrationFromSettings();
                HIDapi.hid_set_nonblocking(handle, 1);
                return;
            }
            form?.AppendTextBox(Loc.Pick("A usar a calibração de fábrica dos analógicos.\r\n", "Using factory stick calibration data.\r\n"));
        }

        stick_cal[!isLeft ? 2 : 0] = (ushort)(((buf[1] << 8) & 0xF00) | buf[0]);
        stick_cal[isLeft ? 1 : 3] = (ushort)((buf[2] << 4) | (buf[1] >> 4));
        stick_cal[isLeft ? 2 : 4] = (ushort)(((buf[4] << 8) & 0xF00) | buf[3]);
        stick_cal[isLeft ? 3 : 5] = (ushort)((buf[5] << 4) | (buf[4] >> 4));
        stick_cal[isLeft ? 4 : 0] = (ushort)(((buf[7] << 8) & 0xF00) | buf[6]);
        stick_cal[!isLeft ? 1 : 5] = (ushort)((buf[8] << 4) | (buf[7] >> 4));

        if (stick_cal.All(v => v == 0))
        {
            LoadDefaultCalibrationFromSettings();
            HIDapi.hid_set_nonblocking(handle, 1);
            return;
        }

        if (isPro)
        {
            bool spi2Ok = TryReadSPI(0x80, (byte)(!isLeft ? 0x12 : 0x1D), 9u, out byte[] buf2);
            bool user2 = spi2Ok && !IsAllSameByte(buf2, 0xFF) && !IsAllSameByte(buf2, 0x00);
            if (!user2)
            {
                spi2Ok = TryReadSPI(0x60, (byte)(!isLeft ? 0x3D : 0x46), 9u, out buf2);
            }
            if (spi2Ok && !IsAllSameByte(buf2, 0xFF) && !IsAllSameByte(buf2, 0x00))
            {
                stick2_cal[isLeft ? 2 : 0] = (ushort)(((buf2[1] << 8) & 0xF00) | buf2[0]);
                stick2_cal[!isLeft ? 1 : 3] = (ushort)((buf2[2] << 4) | (buf2[1] >> 4));
                stick2_cal[!isLeft ? 2 : 4] = (ushort)(((buf2[4] << 8) & 0xF00) | buf2[3]);
                stick2_cal[!isLeft ? 3 : 5] = (ushort)((buf2[5] << 4) | (buf2[4] >> 4));
                stick2_cal[!isLeft ? 4 : 0] = (ushort)(((buf2[7] << 8) & 0xF00) | buf2[6]);
                stick2_cal[isLeft ? 1 : 5] = (ushort)((buf2[8] << 4) | (buf2[7] >> 4));
            }
            if (TryReadSPI(0x60, (byte)(!isLeft ? 0x86 : 0x98), 16u, out byte[] dz2))
            {
                deadzone2 = (ushort)(((dz2[4] << 8) & 0xF00) | dz2[3]);
            }
        }

        if (TryReadSPI(0x60, (byte)(isLeft ? 0x86 : 0x98), 16u, out byte[] dz1))
        {
            deadzone = (ushort)(((dz1[4] << 8) & 0xF00) | dz1[3]);
        }

        if (TryReadSPI(0x80, 0x28, 10u, out byte[] accN)) ReadImuTriple(accN, acc_neutral);
        if (TryReadSPI(0x80, 0x2E, 10u, out byte[] accS)) ReadImuTriple(accS, acc_sensiti);
        if (TryReadSPI(0x80, 0x34, 10u, out byte[] gyrN)) ReadImuTriple(gyrN, gyr_neutral);
        if (TryReadSPI(0x80, 0x3A, 10u, out byte[] gyrS)) ReadImuTriple(gyrS, gyr_sensiti);

        if (gyr_neutral[0] + gyr_neutral[1] + gyr_neutral[2] == -3 ||
            Math.Abs(gyr_neutral[0]) > 100 || Math.Abs(gyr_neutral[1]) > 100 || Math.Abs(gyr_neutral[2]) > 100 ||
            Math.Abs(gyr_sensiti[0] - gyr_neutral[0]) < 100)
        {
            if (TryReadSPI(0x60, 0x20, 10u, out byte[] fAccN)) ReadImuTriple(fAccN, acc_neutral);
            if (TryReadSPI(0x60, 0x26, 10u, out byte[] fAccS)) ReadImuTriple(fAccS, acc_sensiti);
            if (TryReadSPI(0x60, 0x2C, 10u, out byte[] fGyrN)) ReadImuTriple(fGyrN, gyr_neutral);
            if (TryReadSPI(0x60, 0x32, 10u, out byte[] fGyrS)) ReadImuTriple(fGyrS, gyr_sensiti);
        }

        if (TryReadSPI(0x60, 0x50, 12u, out byte[] colorBytes) && !IsAllSameByte(colorBytes, 0xFF))
        {
            BodyColor = Color.FromArgb(colorBytes[0], colorBytes[1], colorBytes[2]);
            ButtonsColor = Color.FromArgb(colorBytes[3], colorBytes[4], colorBytes[5]);
        }

        HIDapi.hid_set_nonblocking(handle, 1);
    }

    internal static void ReadImuTriple(byte[] src, short[] dst)
    {
        if (src.Length < 6) return;
        dst[0] = (short)(src[0] | ((src[1] << 8) & 0xFF00));
        dst[1] = (short)(src[2] | ((src[3] << 8) & 0xFF00));
        dst[2] = (short)(src[4] | ((src[5] << 8) & 0xFF00));
    }

    private bool TryReadSPI(byte addr1, byte addr2, uint len, out byte[] result, bool print = false)
    {
        byte[] buf = { addr2, addr1, 0, 0, (byte)len };
        result = new byte[len];
        for (int i = 0; i < 6; i++)
        {
            if (TrySubcommandUnsafe(0x10, buf, 5u, out byte[] rsp, print: false) &&
                rsp.Length >= 20 + len && rsp[15] == addr2 && rsp[16] == addr1)
            {
                Array.Copy(rsp, 20, result, 0, (int)len);
                if (print) PrintArray(result, DebugType.COMMS, len);
                return true;
            }
        }
        return false;
    }
}
