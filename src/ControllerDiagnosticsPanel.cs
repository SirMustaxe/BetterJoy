using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>
/// Extra diagnostics for <see cref="ControllerInfoForm"/>: a pitch/roll attitude indicator (from the accelerometer),
/// a player/Home LED tester and the battery runtime estimate from <see cref="BatteryTracker"/>.
/// </summary>
public sealed class ControllerDiagnosticsPanel : GroupBox
{
    private const float RadToDeg = 180f / MathF.PI;
    private const int PlayerLedCount = 4;

    private readonly Joycon _joycon;
    private readonly PictureBox _attitude;
    private readonly Label _lblAttitude;
    private readonly Label _lblAutonomy;
    private readonly CheckBox[] _ledBoxes = new CheckBox[PlayerLedCount];
    private bool _ledsTouched;

    private float _pitchDeg;
    private float _rollDeg;

    public ControllerDiagnosticsPanel(Joycon joycon)
    {
        _joycon = joycon ?? throw new ArgumentNullException(nameof(joycon));
        Text = Loc.Pick("Diagnóstico (Inclinação, LEDs, Autonomia)", "Diagnostics (Tilt, LEDs, Runtime)");

        _attitude = new PictureBox { Location = new Point(12, 22), Size = new Size(120, 76), BorderStyle = BorderStyle.FixedSingle };
        _attitude.Paint += (_, e) => DrawAttitude(e.Graphics, _attitude.ClientSize, _pitchDeg, _rollDeg);
        _lblAttitude = new Label { Location = new Point(140, 24), Size = new Size(150, 36) };
        _lblAutonomy = new Label { Location = new Point(140, 62), Size = new Size(300, 36) };

        var lblLeds = new Label { Text = "LEDs:", Location = new Point(450, 26), AutoSize = true };
        for (int i = 0; i < PlayerLedCount; i++)
        {
            _ledBoxes[i] = new CheckBox { Text = $"P{i + 1}", Location = new Point(490 + i * 46, 24), AutoSize = true };
            _ledBoxes[i].CheckedChanged += (_, _) => ApplyPlayerLeds();
        }

        var btnBlinkHome = new Button { Text = Loc.Pick("Piscar Home", "Blink Home"), Location = new Point(450, 58), Size = new Size(96, 28), UseVisualStyleBackColor = true };
        btnBlinkHome.Click += (_, _) => _joycon.BlinkHomeLight();
        var btnHomeOff = new Button { Text = Loc.Pick("Home: ligado", "Home: on"), Location = new Point(552, 58), Size = new Size(96, 28), UseVisualStyleBackColor = true };
        bool homeOn = AppSettings.GetBool("HomeLEDOn", true);
        btnHomeOff.Text = homeOn ? Loc.Pick("Home: ligado", "Home: on") : Loc.Pick("Home: desligado", "Home: off");
        btnHomeOff.Click += (_, _) =>
        {
            homeOn = !homeOn;
            _joycon.SetHomeLight(homeOn);
            btnHomeOff.Text = homeOn ? Loc.Pick("Home: ligado", "Home: on") : Loc.Pick("Home: desligado", "Home: off");
        };
        var btnLedReset = new Button { Text = Loc.Pick("Repor", "Reset"), Location = new Point(654, 58), Size = new Size(64, 28), UseVisualStyleBackColor = true };
        btnLedReset.Click += (_, _) => RestoreLeds();

        Controls.AddRange(new Control[] { _attitude, _lblAttitude, _lblAutonomy, lblLeds, btnBlinkHome, btnHomeOff, btnLedReset });
        Controls.AddRange(_ledBoxes);
    }

    /// <summary>Feeds the latest telemetry (called by the info form's refresh timer).</summary>
    public void UpdateFrom(JoyconTelemetry t)
    {
        if (t == null) return;
        // Tilt from gravity: valid while the controller is roughly still, which is what a tester needs.
        float ax = t.Accel.X, ay = t.Accel.Y, az = t.Accel.Z;
        _pitchDeg = MathF.Atan2(-ax, MathF.Sqrt(ay * ay + az * az)) * RadToDeg;
        _rollDeg = MathF.Atan2(ay, az) * RadToDeg;
        _lblAttitude.Text = Loc.Pick($"Inclinação (pitch): {_pitchDeg,6:F1}°\r\nRotação (roll):     {_rollDeg,6:F1}°", $"Pitch: {_pitchDeg,6:F1}°\r\nRoll:  {_rollDeg,6:F1}°");
        _lblAutonomy.Text = BatteryTracker.Describe(t.SerialNumber);
        _attitude.Invalidate();
    }

    private void ApplyPlayerLeds()
    {
        byte mask = 0;
        for (int i = 0; i < PlayerLedCount; i++)
        {
            if (_ledBoxes[i].Checked) mask |= (byte)(1 << i);
        }
        _ledsTouched = true;
        _joycon.SetPlayerLED(mask);
    }

    /// <summary>Puts the normal player-number LEDs back (also called when the info window closes).</summary>
    public void RestoreLeds()
    {
        if (!_ledsTouched) return;
        foreach (CheckBox box in _ledBoxes) box.Checked = false; // fires ApplyPlayerLeds; overridden just below
        _ledsTouched = false;
        _joycon.SetLEDByPlayerNum(_joycon.PadId);
    }

    private static void DrawAttitude(Graphics g, Size size, float pitchDeg, float rollDeg)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = size.Width / 2f, cy = size.Height / 2f;
        float pitchOffset = Math.Clamp(pitchDeg, -60f, 60f) / 60f * (size.Height / 2f);

        GraphicsState state = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-rollDeg);
        float big = size.Width * 2f;
        using (var sky = new SolidBrush(Color.FromArgb(90, 150, 220)))
        using (var ground = new SolidBrush(Color.FromArgb(150, 110, 70)))
        {
            g.FillRectangle(sky, -big, -big + pitchOffset, big * 2, big);
            g.FillRectangle(ground, -big, pitchOffset, big * 2, big);
        }
        g.DrawLine(Pens.White, -big, pitchOffset, big, pitchOffset);
        g.Restore(state);

        using var marker = new Pen(Color.Gold, 2f);
        g.DrawLine(marker, cx - 24, cy, cx - 8, cy);
        g.DrawLine(marker, cx + 8, cy, cx + 24, cy);
        g.DrawEllipse(marker, cx - 3, cy - 3, 6, 6);
    }
}
