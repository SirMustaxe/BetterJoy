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

/// <summary>Rumble: HD rumble encoding, sending, and feedback from the virtual Xbox/DS4 pads.</summary>
public partial class Joycon
{
    private sealed class Rumble
    {
        private readonly object _queueLock = new();
        private readonly Queue<float[]> _queue = new();

        public Rumble(float[] rumbleInfo)
        {
            _queue.Enqueue(rumbleInfo);
        }

        public bool HasPending
        {
            get
            {
                lock (_queueLock) return _queue.Count > 0;
            }
        }

        public void SetVals(float lowFreq, float highFreq, float amplitude)
        {
            float[] item = { lowFreq, highFreq, amplitude };
            lock (_queueLock)
            {
                if (_queue.Count > 15) _queue.Dequeue();
                _queue.Enqueue(item);
            }
        }

        private static float Clamp(float x, float min, float max) => x < min ? min : (x > max ? max : x);

        private static byte EncodeAmp(float amp)
        {
            if (amp <= 0f) return 0;
            if (amp < 0.117f) return (byte)((Math.Log(amp * 1000f, 2.0) * 32.0 - 96.0) / (5.0 - Math.Pow(amp, 2.0)) - 1.0);
            if (amp < 0.23f) return (byte)(Math.Log(amp * 1000f, 2.0) * 32.0 - 96.0 - 92.0);
            return (byte)((Math.Log(amp * 1000f, 2.0) * 32.0 - 96.0) * 2.0 - 246.0);
        }

        public byte[] GetData()
        {
            float[] vals;
            lock (_queueLock)
            {
                if (_queue.Count == 0) return new byte[] { 0, 1, 64, 64, 0, 1, 64, 64 };
                vals = _queue.Dequeue();
            }

            byte[] buf = new byte[8];
            if (vals[2] <= 0f)
            {
                buf[0] = 0; buf[1] = 1; buf[2] = 64; buf[3] = 64;
            }
            else
            {
                float lf = Clamp(vals[0], 40.875885f, 626.28613f);
                float hf = Clamp(vals[1], 81.75177f, 1252.5723f);
                float amp = Clamp(vals[2], 0f, 1f);

                ushort encodedHf = (ushort)((Math.Round(32.0 * Math.Log(hf * 0.1f, 2.0)) - 96.0) * 4.0);
                byte encodedLf = (byte)(Math.Round(32.0 * Math.Log(lf * 0.1f, 2.0)) - 64.0);
                byte encodedAmp = EncodeAmp(amp);

                ushort hfAmp = (ushort)(Math.Round((double)encodedAmp) * 0.5);
                byte hfOdd = (byte)(hfAmp % 2);
                if (hfOdd > 0) hfAmp--;
                hfAmp >>= 1;
                hfAmp += 64;
                if (hfOdd > 0) hfAmp |= 0x8000;

                encodedAmp = (byte)(encodedAmp - encodedAmp % 2);
                buf[0] = (byte)(encodedHf & 0xFF);
                buf[1] = (byte)(((encodedHf >> 8) & 0xFF) + encodedAmp);
                buf[2] = (byte)(((hfAmp >> 8) & 0xFF) + encodedLf);
                buf[3] = (byte)(hfAmp & 0xFF);
            }

            for (int i = 0; i < 4; i++) buf[4 + i] = buf[i];
            return buf;
        }
    }

    public void ReceiveRumble(Xbox360FeedbackReceivedEventArgs e)
    {
        DebugPrint("Rumble data received: XInput", DebugType.RUMBLE);
        float amp = Math.Max(e.LargeMotor, e.SmallMotor) / 255f;
        SetRumble(lowFreq, highFreq, amp);
        if (other != null && other != this) other.SetRumble(lowFreq, highFreq, amp);
    }

    public void Ds4_FeedbackReceived(DualShock4FeedbackReceivedEventArgs e)
    {
        DebugPrint("Rumble data received: DS4", DebugType.RUMBLE);
        float amp = Math.Max(e.LargeMotor, e.SmallMotor) / 255f;
        SetRumble(lowFreq, highFreq, amp);
        if (other != null && other != this) other.SetRumble(lowFreq, highFreq, amp);
    }

    public void SetRumble(float lowFreqHz, float highFreqHz, float amp)
    {
        if (state > state_.ATTACHED)
        {
            rumble_obj.SetVals(lowFreqHz, highFreqHz, amp);
        }
    }

    private void SendRumble(byte[] buf)
    {
        byte[] packet = new byte[49];
        packet[0] = 0x10;
        packet[1] = global_count;
        global_count = (byte)((global_count + 1) & 0x0F);
        Array.Copy(buf, 0, packet, 2, 8);
        PrintArray(packet, DebugType.RUMBLE, 0u, 0u, "Rumble data sent: {0}");
        lock (_hidLock)
        {
            if (handle != IntPtr.Zero)
            {
                HIDapi.hid_write(handle, packet, new UIntPtr(49u));
            }
        }
    }
}
