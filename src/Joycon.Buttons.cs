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

/// <summary>Button handling: shake, Windows actions, profile combo, power-off and orientation gestures.</summary>
public partial class Joycon
{
    private void DetectShake()
    {
        if (form != null && form.shakeInputEnabled)
        {
            long elapsed = shakeTimer.ElapsedMilliseconds;
            bool shaked = GetAccel().LengthSquared() >= form.shakeSesitivity;
            if ((shaked && elapsed >= shakedTime + form.shakeDelay) || (shaked && shakedTime == 0L))
            {
                shakedTime = elapsed;
                hasShaked = true;
                Simulate(Config.Value("shake"), click: false);
                DebugPrint("Shaked at time: " + shakedTime, DebugType.SHAKE);
            }
            if (hasShaked && elapsed >= shakedTime + 10)
            {
                Simulate(Config.Value("shake"), click: false, up: true);
                DebugPrint("Shake completed", DebugType.SHAKE);
                hasShaked = false;
            }
        }
        else if (shakeTimer.IsRunning)
        {
            shakeTimer.Stop();
        }
    }

    private void Simulate(string s, bool click = true, bool up = false)
    {
        if (string.IsNullOrEmpty(s)) return;
        if (WindowsActions.TryParseCombo(s, out KeyCode[] combo))
        {
            // Shortcuts (Win+G, Alt+Tab...) fire once on press; there is no meaningful "hold" for a combo.
            if (click || !up) WindowsActions.SendCombo(combo);
            return;
        }
        if (s.StartsWith("key_", StringComparison.Ordinal))
        {
            if (!int.TryParse(s.Substring(4), out int code)) return;
            KeyCode key = (KeyCode)code;
            if (click) WindowsInput.Simulate.Events().Click(key).Invoke();
            else if (up) WindowsInput.Simulate.Events().Release(key).Invoke();
            else WindowsInput.Simulate.Events().Hold(key).Invoke();
        }
        else if (s.StartsWith("mse_", StringComparison.Ordinal))
        {
            if (!int.TryParse(s.Substring(4), out int code)) return;
            ButtonCode btn = (ButtonCode)code;
            if (click)
            {
                WindowsInput.Simulate.Events().Click(btn).Invoke();
            }
            else if (dragToggle)
            {
                if (!up)
                {
                    mouse_toggle_btn.TryGetValue((int)btn, out bool held);
                    if (held) WindowsInput.Simulate.Events().Release(btn).Invoke();
                    else WindowsInput.Simulate.Events().Hold(btn).Invoke();
                    mouse_toggle_btn[(int)btn] = !held;
                }
            }
            else if (up)
            {
                WindowsInput.Simulate.Events().Release(btn).Invoke();
            }
            else
            {
                WindowsInput.Simulate.Events().Hold(btn).Invoke();
            }
        }
    }

    private void HandleCaptureAndProfileCombo()
    {
        const int capture = (int)Button.CAPTURE;
        const int minus = (int)Button.MINUS;

        if (!ProfileSwitchCombo)
        {
            if (buttons_down[capture]) Simulate(captureMapping);
            return;
        }

        if (buttons_down[capture]) captureComboUsed = false;
        if (buttons[capture] && buttons_down[minus])
        {
            captureComboUsed = true;
            CycleProfile();
        }
        if (buttons_up[capture] && !captureComboUsed) Simulate(captureMapping);
    }

    /// <summary>
    /// Capture + Minus: moves to the next profile. A controller with a pinned profile cycles its own;
    /// otherwise the global profile changes. A short rumble confirms the switch.
    /// </summary>
    private void CycleProfile()
    {
        ControllerProfile pinned = ProfileManager.GetAssignedProfile(serial_number);
        ControllerProfile next = ProfileManager.NextProfile(pinned ?? ProfileManager.ActiveProfile);
        if (next == null) return;

        if (pinned != null)
        {
            ProfileManager.AssignProfile(serial_number, next);
            ApplyProfile(next);
        }
        else if (form != null && !form.IsDisposed && form.IsHandleCreated)
        {
            form.BeginInvoke(new Action(() => form.ActivateProfileFromController(next)));
        }
        form?.AppendTextBox(Loc.Pick($"{DisplayName}: perfil -> {next.Name}\r\n", $"{DisplayName}: profile -> {next.Name}\r\n"));
        Notifications.ProfileChanged(DisplayName, next.Name);

        SetRumble(160f, 320f, 0.6f);
        System.Threading.Tasks.Task.Delay(ProfileSwitchRumbleMs).ContinueWith(_ => SetRumble(160f, 320f, 0f));
    }

    private void SimulateContinous(int origin, string s)
    {
        if (!string.IsNullOrEmpty(s) && s.StartsWith("joy_", StringComparison.Ordinal))
        {
            if (int.TryParse(s.Substring(4), out int idx) && idx >= 0 && idx < buttons.Length)
            {
                buttons[idx] |= buttons[origin];
            }
        }
    }

    private void DoThingsWithButtons()
    {
        int powerBtn = (isPro || !isLeft || other != null) ? 7 : 9;
        long now = Stopwatch.GetTimestamp();
        if (HomeLongPowerOff && buttons[powerBtn] && buttons_down_timestamp[powerBtn] > 0 &&
            (now - buttons_down_timestamp[powerBtn]) / (double)(Stopwatch.Frequency / 1000.0) > 2000.0)
        {
            if (other != null && other != this) other.PowerOff();
            PowerOff();
            return;
        }

        if (ChangeOrientationDoubleClick && buttons_down[10] && !isPro)
        {
            if (lastDoubleClick != -1 && (buttons_down_timestamp[10] - lastDoubleClick) / (double)(Stopwatch.Frequency / 1000.0) < 300.0)
            {
                if (form != null && PadId >= 0 && PadId < form.con.Count)
                {
                    form.BeginInvoke(new Action(() => form.conBtnClick(form.con[PadId], EventArgs.Empty)));
                }
                lastDoubleClick = buttons_down_timestamp[10];
                return;
            }
            lastDoubleClick = buttons_down_timestamp[10];
        }

        switch (_inactivity.Evaluate(DateTime.UtcNow, (int)PowerOffInactivityMins))
        {
            case InactivityAction.Warn:
                Notifications.InactivityWarning(DisplayName, () => _inactivity.Touch(DateTime.UtcNow));
                Notifications.PulseRumble(this, pulses: 1);
                break;
            case InactivityAction.PowerOff:
                if (other != null && other != this) other.PowerOff();
                PowerOff();
                return;
        }

        DetectShake();
        HandleCaptureAndProfileCombo();
        if (buttons_down[(int)Button.HOME]) Simulate(homeMapping);
        SimulateContinous((int)Button.CAPTURE, captureMapping);
        SimulateContinous((int)Button.HOME, homeMapping);

        if (isLeft)
        {
            if (buttons_down[4]) Simulate(Config.Value("sl_l"), click: false);
            if (buttons_up[4]) Simulate(Config.Value("sl_l"), click: false, up: true);
            if (buttons_down[5]) Simulate(Config.Value("sr_l"), click: false);
            if (buttons_up[5]) Simulate(Config.Value("sr_l"), click: false, up: true);
            SimulateContinous(4, Config.Value("sl_l"));
            SimulateContinous(5, Config.Value("sr_l"));
        }
        else
        {
            if (buttons_down[4]) Simulate(Config.Value("sl_r"), click: false);
            if (buttons_up[4]) Simulate(Config.Value("sl_r"), click: false, up: true);
            if (buttons_down[5]) Simulate(Config.Value("sr_r"), click: false);
            if (buttons_up[5]) Simulate(Config.Value("sr_r"), click: false, up: true);
            SimulateContinous(4, Config.Value("sl_r"));
            SimulateContinous(5, Config.Value("sr_r"));
        }

        cur_rotation = AHRS.GetEulerAngles();
        float dt = 0.015f;

        if (GyroAnalogSliders && (other != null || isPro))
        {
            Button leftTriggerBtn = isLeft ? Button.SHOULDER_2 : Button.SHOULDER2_2;
            Button rightTriggerBtn = isLeft ? Button.SHOULDER2_2 : Button.SHOULDER_2;
            Joycon leftCon = isLeft ? this : (isPro ? this : other);
            Joycon rightCon = !isLeft ? this : (isPro ? this : other);

            int dLeft = UseFilteredIMU && leftCon.cur_rotation != null
                ? (int)(GyroAnalogSensitivity * (leftCon.cur_rotation[0] - leftCon.cur_rotation[3]))
                : (int)(GyroAnalogSensitivity * (leftCon.gyr_g.Y * dt));
            int dRight = UseFilteredIMU && rightCon.cur_rotation != null
                ? (int)(GyroAnalogSensitivity * (rightCon.cur_rotation[0] - rightCon.cur_rotation[3]))
                : (int)(GyroAnalogSensitivity * (rightCon.gyr_g.Y * dt));

            sliderVal[0] = buttons[(int)leftTriggerBtn] ? (byte)Math.Clamp(sliderVal[0] + dLeft, 0, 255) : (byte)0;
            sliderVal[1] = buttons[(int)rightTriggerBtn] ? (byte)Math.Clamp(sliderVal[1] + dRight, 0, 255) : (byte)0;
        }

        string activeGyroCfg = Config.Value("active_gyro");
        if (activeGyroCfg.StartsWith("joy_", StringComparison.Ordinal) && int.TryParse(activeGyroCfg.Substring(4), out int agIdx) && agIdx >= 0 && agIdx < 20)
        {
            if (GyroHoldToggle)
            {
                if (buttons_down[agIdx] || (other != null && other.buttons_down[agIdx])) active_gyro = true;
                else if (buttons_up[agIdx] || (other != null && other.buttons_up[agIdx])) active_gyro = false;
            }
            else if (buttons_down[agIdx] || (other != null && other.buttons_down[agIdx]))
            {
                active_gyro = !active_gyro;
            }
        }

        if (extraGyroFeature.StartsWith("joy", StringComparison.OrdinalIgnoreCase))
        {
            if (activeGyroCfg == "0" || active_gyro)
            {
                float[] target = extraGyroFeature == "joy_left" ? stick : stick2;
                float dx = UseFilteredIMU ? GyroStickSensitivityX * (cur_rotation[1] - cur_rotation[4]) : GyroStickSensitivityX * (gyr_g.Z * dt);
                float dy = UseFilteredIMU ? -GyroStickSensitivityY * (cur_rotation[0] - cur_rotation[3]) : -GyroStickSensitivityY * (gyr_g.Y * dt);
                float red = GyroStickReduction == 0f ? 1f : GyroStickReduction;
                target[0] = Math.Clamp(target[0] / red + dx, -1f, 1f);
                target[1] = Math.Clamp(target[1] / red + dy, -1f, 1f);
            }
        }
        else if (string.Equals(extraGyroFeature, "mouse", StringComparison.OrdinalIgnoreCase))
        {
            bool leftHanded = AppSettings.GetBool("GyroMouseLeftHanded", false);
            if (!isPro && other != null && !(leftHanded ? isLeft : !isLeft)) return;

            if (activeGyroCfg == "0" || active_gyro)
            {
                int mx = UseFilteredIMU ? (int)(GyroMouseSensitivityX * (cur_rotation[1] - cur_rotation[4])) : (int)(GyroMouseSensitivityX * (gyr_g.Z * dt));
                int my = UseFilteredIMU ? (int)(-GyroMouseSensitivityY * (cur_rotation[0] - cur_rotation[3])) : (int)(-GyroMouseSensitivityY * (gyr_g.Y * dt));
                if (mx != 0 || my != 0) WindowsInput.Simulate.Events().MoveBy(mx, my).Invoke();
            }

            string resetMouseCfg = Config.Value("reset_mouse");
            if (resetMouseCfg.StartsWith("joy_", StringComparison.Ordinal) && int.TryParse(resetMouseCfg.Substring(4), out int rmIdx) && rmIdx >= 0 && rmIdx < 20)
            {
                if (buttons_down[rmIdx] || (other != null && other.buttons_down[rmIdx]))
                {
                    WindowsInput.Simulate.Events().MoveTo(Screen.PrimaryScreen.Bounds.Width / 2, Screen.PrimaryScreen.Bounds.Height / 2).Invoke();
                }
            }
        }
    }

    private void UpdateButtonEdges()
    {
        long ts = Stopwatch.GetTimestamp();
        lock (buttons_up)
        {
            lock (buttons_down)
            {
                bool anyChanged = false;
                for (int j = 0; j < buttons.Length; j++)
                {
                    buttons_up[j] = down_[j] & !buttons[j];
                    buttons_down[j] = !down_[j] & buttons[j];
                    if (down_[j] != buttons[j])
                    {
                        buttons_down_timestamp[j] = buttons[j] ? ts : -1L;
                    }
                    if (buttons_up[j] || buttons_down[j]) anyChanged = true;
                }
                if (anyChanged) _inactivity.Touch(DateTime.UtcNow);
            }
        }
    }
}
