using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BetterJoyForCemu;

public class ControllerInfoForm : Form
{
    private readonly Joycon _joycon;
    private readonly Timer _refreshTimer;

    private readonly Label _lblTitle;
    private readonly Label _lblIdentity;
    private readonly Label _lblBattery;
    private readonly ProgressBar _pbBattery;
    private readonly Label _lblStats;
    private readonly Panel _pnlShellColor;
    private readonly Panel _pnlBtnColor;

    private readonly PictureBox _picStickL;
    private readonly PictureBox _picStickR;
    private readonly Label _lblStickL;
    private readonly Label _lblStickR;
    private readonly Label _lblImu;
    private readonly Label _lblButtons;

    private JoyconTelemetry _latest;
    private readonly ControllerDiagnosticsPanel _diagnostics;

    public ControllerInfoForm(Joycon joycon)
    {
        _joycon = joycon ?? throw new ArgumentNullException(nameof(joycon));

        Text = Loc.T("info_title");
        ClientSize = new Size(760, 626);
        MinimumSize = new Size(700, 586);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9f);
        Icon = Properties.Resources.betterjoyforcemu_icon;
        BackColor = Color.FromArgb(247, 249, 252);

        // Left Telemetry Card
        var grpInfo = new GroupBox
        {
            Text = Loc.Pick("Hardware & Bateria", "Hardware & Battery"),
            Location = new Point(12, 12),
            Size = new Size(320, 404)
        };

        _lblTitle = new Label
        {
            Location = new Point(12, 24),
            Size = new Size(296, 24),
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = Color.FromArgb(20, 60, 110)
        };

        _lblIdentity = new Label
        {
            Location = new Point(12, 54),
            Size = new Size(296, 150),
            Font = new Font("Segoe UI", 9f)
        };

        var lblColors = new Label { Text = Loc.Pick("Cores SPI:", "SPI colors:"), Location = new Point(12, 210), AutoSize = true };
        _pnlShellColor = new Panel { Location = new Point(92, 208), Size = new Size(28, 20), BorderStyle = BorderStyle.FixedSingle };
        _pnlBtnColor = new Panel { Location = new Point(126, 208), Size = new Size(28, 20), BorderStyle = BorderStyle.FixedSingle };

        _lblBattery = new Label
        {
            Location = new Point(12, 244),
            Size = new Size(296, 22),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        _pbBattery = new ProgressBar
        {
            Location = new Point(12, 270),
            Size = new Size(296, 20),
            Maximum = 100
        };

        _lblStats = new Label
        {
            Location = new Point(12, 302),
            Size = new Size(296, 92),
            ForeColor = Color.FromArgb(60, 70, 85)
        };

        grpInfo.Controls.AddRange(new Control[]
        {
            _lblTitle, _lblIdentity, lblColors, _pnlShellColor, _pnlBtnColor,
            _lblBattery, _pbBattery, _lblStats
        });

        // Right Live Tester Card
        var grpLive = new GroupBox
        {
            Text = Loc.Pick("Estado em Tempo Real (Analógicos, Botões, Giroscópio)", "Live State (Sticks, Buttons, Gyro)"),
            Location = new Point(342, 12),
            Size = new Size(406, 404)
        };

        _picStickL = new PictureBox { Location = new Point(22, 28), Size = new Size(156, 156), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        _picStickR = new PictureBox { Location = new Point(226, 28), Size = new Size(156, 156), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        _picStickL.Paint += (_, e) => DrawStick(e.Graphics, _picStickL.ClientSize, _latest?.StickLeft, _latest?.DeadzoneLeft ?? 200);
        _picStickR.Paint += (_, e) => DrawStick(e.Graphics, _picStickR.ClientSize, _latest?.StickRight, _latest?.DeadzoneRight ?? 200);

        _lblStickL = new Label { Location = new Point(22, 188), Size = new Size(156, 36), TextAlign = ContentAlignment.TopCenter };
        _lblStickR = new Label { Location = new Point(226, 188), Size = new Size(156, 36), TextAlign = ContentAlignment.TopCenter };

        _lblImu = new Label
        {
            Location = new Point(16, 232),
            Size = new Size(374, 58),
            Font = new Font("Consolas", 8.5f),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(6)
        };

        _lblButtons = new Label
        {
            Location = new Point(16, 298),
            Size = new Size(374, 92),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(6)
        };

        grpLive.Controls.AddRange(new Control[]
        {
            _picStickL, _picStickR, _lblStickL, _lblStickR, _lblImu, _lblButtons
        });

        // Bottom Actions
        var btnRumble = new Button { Text = Loc.Pick("Testar Vibração", "Test Rumble"), Location = new Point(12, 428), Size = new Size(130, 34), UseVisualStyleBackColor = true };
        btnRumble.Click += async (_, _) =>
        {
            _joycon.SetRumble(160f, 320f, 0.85f);
            await Task.Delay(350);
            _joycon.SetRumble(160f, 320f, 0f);
        };

        var btnRecenter = new Button { Text = Loc.Pick("Recentrar Gyro", "Recenter Gyro"), Location = new Point(150, 428), Size = new Size(120, 34), UseVisualStyleBackColor = true };
        btnRecenter.Click += (_, _) => _joycon.RecenterGyro();

        var btnCalibrate = new Button { Text = Loc.Pick("Calibrar...", "Calibrate..."), Location = new Point(278, 428), Size = new Size(110, 34), UseVisualStyleBackColor = true };
        btnCalibrate.Click += (_, _) => new CalibrateForm(_joycon).ShowDialog(this);

        var btnPowerOff = new Button
        {
            Text = Loc.Pick("Desligar Comando (Poupar Bateria)", "Power Off Controller (Save Battery)"),
            Location = new Point(396, 428),
            Size = new Size(235, 34),
            BackColor = Color.FromArgb(195, 55, 55),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        btnPowerOff.FlatAppearance.BorderSize = 0;
        btnPowerOff.Click += (_, _) =>
        {
            _joycon.PowerOff();
            Program.mgr?.TriggerCleanUp();
            Close();
        };

        var btnClose = new Button { Text = Loc.T("close"), Location = new Point(648, 428), Size = new Size(100, 34), UseVisualStyleBackColor = true };
        btnClose.Click += (_, _) => Close();

        // Per-controller profile (pinned by serial/MAC); "global" follows the main window's profile.
        var lblProfile = new Label { Text = Loc.Pick("Perfil deste comando:", "This controller's profile:"), Location = new Point(12, 476), AutoSize = true };
        var cmbProfile = BuildProfileSelector(new Point(150, 472));

        _diagnostics = new ControllerDiagnosticsPanel(_joycon) { Location = new Point(12, 506), Size = new Size(736, 108) };

        Controls.AddRange(new Control[]
        {
            grpInfo, grpLive, btnRumble, btnRecenter, btnCalibrate, btnPowerOff, btnClose, lblProfile, cmbProfile, _diagnostics
        });

        _refreshTimer = new Timer { Interval = 33 };
        _refreshTimer.Tick += (_, _) => RefreshView();
        _refreshTimer.Start();
        FormClosing += (_, _) =>
        {
            _refreshTimer.Stop();
            _diagnostics.RestoreLeds();
        };

        RefreshView();
    }

    private static string FollowGlobalLabel => Loc.Pick("(Seguir perfil global)", "(Follow global profile)");

    private ComboBox BuildProfileSelector(Point location)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = location, Size = new Size(300, 23) };
        combo.Items.Add(FollowGlobalLabel);
        foreach (ControllerProfile p in ProfileManager.GetAllProfiles()) combo.Items.Add(p);

        ControllerProfile pinned = ProfileManager.GetAssignedProfile(_joycon.serial_number);
        object current = FollowGlobalLabel;
        if (pinned != null)
        {
            foreach (object item in combo.Items)
            {
                if (item is ControllerProfile p && p.Id == pinned.Id) current = item;
            }
        }
        combo.SelectedItem = current;

        combo.SelectedIndexChanged += (_, _) =>
        {
            ControllerProfile chosen = combo.SelectedItem as ControllerProfile;
            ProfileManager.AssignProfile(_joycon.serial_number, chosen);
            Program.mgr?.ApplyEffectiveProfile(_joycon);
            Program.mgr?.form?.AppendTextBox(
                $"{_joycon.DisplayName}: {(chosen == null ? Loc.Pick("segue o perfil global", "follows the global profile") : Loc.Pick("perfil fixo ", "pinned profile ") + chosen.Name)}\r\n");
        };
        return combo;
    }

    private void RefreshView()
    {
        if (_joycon.state <= Joycon.state_.DROPPED)
        {
            _refreshTimer.Stop();
            _lblBattery.Text = Loc.Pick("Estado: Desligado / Desconectado", "State: Off / Disconnected");
            return;
        }

        JoyconTelemetry t = _joycon.GetTelemetry();
        _latest = t;

        _lblTitle.Text = $"{t.DisplayName} ({t.Transport})";
        _lblIdentity.Text =
            $"VID / PID: 0x{t.VendorId:X4} : 0x{t.ProductId:X4}\r\n" +
            $"MAC: {t.MacAddress}\r\n" +
            $"Serial: {(string.IsNullOrEmpty(t.SerialNumber) ? "-" : t.SerialNumber)}\r\n" +
            $"Firmware: {(string.IsNullOrEmpty(t.FirmwareVersion) ? Loc.Pick("N/D", "N/A") : t.FirmwareVersion)}\r\n" +
            Loc.Pick("3.ª Marca: ", "3rd party: ") + (t.IsThirdParty ? Loc.Pick("Sim", "Yes") : Loc.Pick("Não (Nativo)", "No (Native)")) + "\r\n" +
            Loc.Pick($"Saída Windows: {t.VirtualOutputType}\r\n", $"Windows output: {t.VirtualOutputType}\r\n") +
            Loc.Pick($"Perfil Ativo: {t.ActiveProfileName}", $"Active profile: {t.ActiveProfileName}");

        _pnlShellColor.BackColor = t.BodyColor.IsEmpty ? SystemColors.Control : t.BodyColor;
        _pnlBtnColor.BackColor = t.ButtonsColor.IsEmpty ? SystemColors.Control : t.ButtonsColor;

        string chg = t.IsCharging ? Loc.Pick(" (A carregar ⚡)", " (Charging ⚡)") : Loc.Pick(" (A usar bateria)", " (On battery)");
        _lblBattery.Text = Loc.Pick($"Bateria: {t.BatteryPercent}%{chg} [nível {t.BatteryRaw}/4]", $"Battery: {t.BatteryPercent}%{chg} [level {t.BatteryRaw}/4]");
        _pbBattery.Value = Math.Clamp(t.BatteryPercent, 0, 100);

        _lblStats.Text =
            Loc.Pick($"Estado HID: {t.StateName}\r\n", $"HID state: {t.StateName}\r\n") +
            Loc.Pick($"Taxa de Relatórios: {t.PacketRateHz} Hz\r\n", $"Report rate: {t.PacketRateHz} Hz\r\n") +
            Loc.Pick($"Total de Pacotes: {t.PacketCounter:N0}\r\n", $"Total packets: {t.PacketCounter:N0}\r\n") +
            $"Deadzone L/R: {t.DeadzoneLeft} / {t.DeadzoneRight}";

        _lblStickL.Text = Loc.Pick($"Esq: ({t.StickLeft[0]:F2}, {t.StickLeft[1]:F2})\r\nRaw: {t.RawStickLeft[0]}, {t.RawStickLeft[1]}", $"L: ({t.StickLeft[0]:F2}, {t.StickLeft[1]:F2})\r\nRaw: {t.RawStickLeft[0]}, {t.RawStickLeft[1]}");
        _lblStickR.Text = Loc.Pick($"Dir: ({t.StickRight[0]:F2}, {t.StickRight[1]:F2})\r\nRaw: {t.RawStickRight[0]}, {t.RawStickRight[1]}", $"R: ({t.StickRight[0]:F2}, {t.StickRight[1]:F2})\r\nRaw: {t.RawStickRight[0]}, {t.RawStickRight[1]}");
        _picStickL.Invalidate();
        _picStickR.Invalidate();

        _lblImu.Text =
            $"Accel (g): X={t.Accel.X,6:F2}  Y={t.Accel.Y,6:F2}  Z={t.Accel.Z,6:F2}\r\n" +
            $"Gyro (°/s): X={t.Gyro.X,6:F1}  Y={t.Gyro.Y,6:F1}  Z={t.Gyro.Z,6:F1}";

        var pressed = new System.Collections.Generic.List<string>();
        string[] names = Enum.GetNames(typeof(Joycon.Button));
        for (int i = 0; i < t.Buttons.Length && i < names.Length; i++)
        {
            if (t.Buttons[i]) pressed.Add(names[i]);
        }
        _lblButtons.Text = Loc.Pick("Botões premidos:\r\n", "Pressed buttons:\r\n") + (pressed.Count > 0 ? string.Join(", ", pressed) : Loc.Pick("(nenhum)", "(none)"));
        _diagnostics.UpdateFrom(t);
    }

    private static void DrawStick(Graphics g, Size sz, float[] stick, ushort dz)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = 10;
        int d = Math.Min(sz.Width, sz.Height) - pad * 2;
        int cx = sz.Width / 2;
        int cy = sz.Height / 2;

        using var borderPen = new Pen(Color.FromArgb(190, 200, 215));
        g.DrawEllipse(borderPen, cx - d / 2, cy - d / 2, d, d);
        g.DrawLine(Pens.Gainsboro, cx - d / 2, cy, cx + d / 2, cy);
        g.DrawLine(Pens.Gainsboro, cx, cy - d / 2, cx, cy + d / 2);

        float dzRadius = Math.Clamp(dz / 2048f, 0f, 0.8f) * (d / 2f);
        if (dzRadius > 1f)
        {
            using var dzBrush = new SolidBrush(Color.FromArgb(30, 255, 160, 0));
            g.FillEllipse(dzBrush, cx - dzRadius, cy - dzRadius, dzRadius * 2, dzRadius * 2);
        }

        float sx = stick != null ? Math.Clamp(stick[0], -1f, 1f) : 0f;
        float sy = stick != null ? Math.Clamp(stick[1], -1f, 1f) : 0f;
        float px = cx + sx * (d / 2f);
        float py = cy - sy * (d / 2f);
        g.FillEllipse(Brushes.DodgerBlue, px - 5, py - 5, 10, 10);
    }
}
