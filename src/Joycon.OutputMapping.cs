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

/// <summary>Mapping of controller state to the virtual Xbox 360 / DualShock 4 pads, and stick math.</summary>
public partial class Joycon
{
    internal static float[] CenterSticks(ushort[] vals, ushort[] cal, ushort dz)
    {
        float[] s = new float[2];
        float dx = vals[0] - cal[2];
        float dy = vals[1] - cal[3];
        if (dx * dx + dy * dy < (float)(dz * dz)) return s;

        ushort divX = dx > 0f ? cal[0] : cal[4];
        ushort divY = dy > 0f ? cal[1] : cal[5];
        s[0] = divX > 0 ? Math.Clamp(dx / divX, -1.2f, 1.2f) : 0f;
        s[1] = divY > 0 ? Math.Clamp(dy / divY, -1.2f, 1.2f) : 0f;
        return s;
    }

    internal static short CastStickValue(float v) =>
        (short)Math.Clamp(v * (v > 0f ? 32767f : 32768f), -32768f, 32767f);

    internal static byte CastStickValueByte(float v) =>
        (byte)Math.Clamp(127f - v * 255f, 0f, 255f);

    private static OutputControllerXbox360InputState MapToXbox360Input(Joycon input)
    {
        OutputControllerXbox360InputState result = default;
        bool swapAB = input.swapAB;
        bool swapXY = input.swapXY;
        bool isPro = input.isPro;
        bool isLeft = input.isLeft;
        bool isSnes = input.isSnes;
        Joycon other = input.other;
        bool gyroAnalogSliders = input.GyroAnalogSliders;
        bool[] btns = input.buttons;
        float[] stk = input.stick;
        float[] stk2 = input.stick2;
        byte[] sliders = input.sliderVal;

        if (isPro)
        {
            result.a = btns[!swapAB ? 13 : 14];
            result.b = btns[!swapAB ? 14 : 13];
            result.y = btns[!swapXY ? 16 : 15];
            result.x = btns[!swapXY ? 15 : 16];
            result.dpad_up = btns[3];
            result.dpad_down = btns[0];
            result.dpad_left = btns[2];
            result.dpad_right = btns[1];
            result.back = btns[6];
            result.start = btns[8];
            result.guide = btns[7];
            result.shoulder_left = btns[11];
            result.shoulder_right = btns[18];
            result.thumb_stick_left = btns[10];
            result.thumb_stick_right = btns[17];
        }
        else if (other != null)
        {
            result.a = btns[swapAB ? (!isLeft ? 1 : 14) : (isLeft ? 13 : 0)];
            result.b = btns[!swapAB ? (!isLeft ? 1 : 14) : (isLeft ? 13 : 0)];
            result.y = btns[swapXY ? (isLeft ? 15 : 2) : (isLeft ? 16 : 3)];
            result.x = btns[!swapXY ? (isLeft ? 15 : 2) : (isLeft ? 16 : 3)];
            result.dpad_up = btns[isLeft ? 3 : 16];
            result.dpad_down = btns[!isLeft ? 13 : 0];
            result.dpad_left = btns[isLeft ? 2 : 15];
            result.dpad_right = btns[isLeft ? 1 : 14];
            result.back = btns[6];
            result.start = btns[8];
            result.guide = btns[7];
            result.shoulder_left = btns[isLeft ? 11 : 18];
            result.shoulder_right = btns[isLeft ? 18 : 11];
            result.thumb_stick_left = btns[isLeft ? 10 : 17];
            result.thumb_stick_right = btns[isLeft ? 17 : 10];
        }
        else
        {
            result.a = btns[swapAB ? (!isLeft ? 3 : 0) : (!isLeft ? 1 : 2)];
            result.b = btns[!swapAB ? (!isLeft ? 3 : 0) : (!isLeft ? 1 : 2)];
            result.y = btns[swapXY ? (isLeft ? 3 : 0) : (isLeft ? 1 : 2)];
            result.x = btns[!swapXY ? (isLeft ? 3 : 0) : (isLeft ? 1 : 2)];
            result.back = btns[6] | btns[7];
            result.start = btns[8] | btns[9];
            result.shoulder_left = btns[4];
            result.shoulder_right = btns[5];
            result.thumb_stick_left = btns[10];
        }

        if (Config.Value("home") != "0") result.guide = false;

        if (!isSnes)
        {
            if (other != null || isPro)
            {
                result.axis_left_x = CastStickValue((other == input && !isLeft) ? stk2[0] : stk[0]);
                result.axis_left_y = CastStickValue((other == input && !isLeft) ? stk2[1] : stk[1]);
                result.axis_right_x = CastStickValue((other == input && !isLeft) ? stk[0] : stk2[0]);
                result.axis_right_y = CastStickValue((other == input && !isLeft) ? stk[1] : stk2[1]);
            }
            else
            {
                result.axis_left_y = CastStickValue((isLeft ? 1f : -1f) * stk[0]);
                result.axis_left_x = CastStickValue((!isLeft ? 1f : -1f) * stk[1]);
            }
        }

        if (other != null || isPro)
        {
            byte lv = gyroAnalogSliders ? sliders[0] : byte.MaxValue;
            byte rv = gyroAnalogSliders ? sliders[1] : byte.MaxValue;
            result.trigger_left = (byte)(btns[isLeft ? 12 : 19] ? lv : 0);
            result.trigger_right = (byte)(btns[isLeft ? 19 : 12] ? rv : 0);
        }
        else
        {
            result.trigger_left = (byte)(btns[isLeft ? 12 : 11] ? 255 : 0);
            result.trigger_right = (byte)(btns[isLeft ? 11 : 12] ? 255 : 0);
        }
        return result;
    }

    public static OutputControllerDualShock4InputState MapToDualShock4Input(Joycon input)
    {
        OutputControllerDualShock4InputState result = default;
        bool swapAB = input.swapAB;
        bool swapXY = input.swapXY;
        bool isPro = input.isPro;
        bool isLeft = input.isLeft;
        bool isSnes = input.isSnes;
        Joycon other = input.other;
        bool gyroAnalogSliders = input.GyroAnalogSliders;
        bool[] btns = input.buttons;
        float[] stk = input.stick;
        float[] stk2 = input.stick2;
        byte[] sliders = input.sliderVal;

        if (isPro)
        {
            result.cross = btns[!swapAB ? 13 : 14];
            result.circle = btns[!swapAB ? 14 : 13];
            result.triangle = btns[!swapXY ? 16 : 15];
            result.square = btns[!swapXY ? 15 : 16];
            result.dPad = ComputeDpad(btns[3], btns[0], btns[2], btns[1]);
            result.share = btns[9];
            result.options = btns[8];
            result.ps = btns[7];
            result.touchpad = btns[6];
            result.shoulder_left = btns[11];
            result.shoulder_right = btns[18];
            result.thumb_left = btns[10];
            result.thumb_right = btns[17];
        }
        else if (other != null)
        {
            result.cross = !swapAB ? btns[isLeft ? 13 : 0] : btns[!isLeft ? 1 : 14];
            result.circle = swapAB ? btns[isLeft ? 13 : 0] : btns[!isLeft ? 1 : 14];
            result.triangle = !swapXY ? btns[isLeft ? 16 : 3] : btns[isLeft ? 15 : 2];
            result.square = swapXY ? btns[isLeft ? 16 : 3] : btns[isLeft ? 15 : 2];
            result.dPad = ComputeDpad(btns[isLeft ? 3 : 16], btns[!isLeft ? 13 : 0], btns[isLeft ? 2 : 15], btns[isLeft ? 1 : 14]);
            result.share = btns[9];
            result.options = btns[8];
            result.ps = btns[7];
            result.touchpad = btns[6];
            result.shoulder_left = btns[isLeft ? 11 : 18];
            result.shoulder_right = btns[isLeft ? 18 : 11];
            result.thumb_left = btns[isLeft ? 10 : 17];
            result.thumb_right = btns[isLeft ? 17 : 10];
        }
        else
        {
            result.cross = !swapAB ? btns[!isLeft ? 1 : 2] : btns[!isLeft ? 3 : 0];
            result.circle = swapAB ? btns[!isLeft ? 1 : 2] : btns[!isLeft ? 3 : 0];
            result.triangle = !swapXY ? btns[isLeft ? 1 : 2] : btns[isLeft ? 3 : 0];
            result.square = swapXY ? btns[isLeft ? 1 : 2] : btns[isLeft ? 3 : 0];
            result.ps = btns[6] | btns[7];
            result.options = btns[8] | btns[9];
            result.shoulder_left = btns[4];
            result.shoulder_right = btns[5];
            result.thumb_left = btns[10];
        }

        if (Config.Value("home") != "0") result.ps = false;

        if (!isSnes)
        {
            if (other != null || isPro)
            {
                result.thumb_left_x = CastStickValueByte((other == input && !isLeft) ? -stk2[0] : -stk[0]);
                result.thumb_left_y = CastStickValueByte((other == input && !isLeft) ? stk2[1] : stk[1]);
                result.thumb_right_x = CastStickValueByte((other == input && !isLeft) ? -stk[0] : -stk2[0]);
                result.thumb_right_y = CastStickValueByte((other == input && !isLeft) ? stk[1] : stk2[1]);
            }
            else
            {
                result.thumb_left_y = CastStickValueByte((isLeft ? 1f : -1f) * stk[0]);
                result.thumb_left_x = CastStickValueByte((isLeft ? 1f : -1f) * stk[1]);
            }
        }

        if (other != null || isPro)
        {
            byte lv = gyroAnalogSliders ? sliders[0] : byte.MaxValue;
            byte rv = gyroAnalogSliders ? sliders[1] : byte.MaxValue;
            result.trigger_left_value = (byte)(btns[isLeft ? 12 : 19] ? lv : 0);
            result.trigger_right_value = (byte)(btns[isLeft ? 19 : 12] ? rv : 0);
        }
        else
        {
            result.trigger_left_value = (byte)(btns[isLeft ? 12 : 11] ? 255 : 0);
            result.trigger_right_value = (byte)(btns[isLeft ? 11 : 12] ? 255 : 0);
        }

        result.trigger_left = result.trigger_left_value > 0;
        result.trigger_right = result.trigger_right_value > 0;
        return result;
    }

    internal static DpadDirection ComputeDpad(bool up, bool down, bool left, bool right)
    {
        if (up)
        {
            if (left) return DpadDirection.Northwest;
            if (right) return DpadDirection.Northeast;
            return DpadDirection.North;
        }
        if (down)
        {
            if (left) return DpadDirection.Southwest;
            if (right) return DpadDirection.Southeast;
            return DpadDirection.South;
        }
        if (left) return DpadDirection.West;
        if (right) return DpadDirection.East;
        return DpadDirection.None;
    }
}
