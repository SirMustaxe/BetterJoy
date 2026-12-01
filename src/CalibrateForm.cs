using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BetterJoyForCemu;

public class CalibrateForm : Form
{
    private readonly ComboBox _cmbController;
    private readonly PictureBox _picLeft;
    private readonly PictureBox _picRight;
    private readonly Label _lblLeftVals;
    private readonly Label _lblRightVals;
    private readonly TrackBar _tbDzLeft;
    private readonly TrackBar _tbDzRight;
    private readonly Label _lblDzLeft;
    private readonly Label _lblDzRight;
    private readonly Label _lblStatus;
    private readonly Button _btnCenterSticks;
    private readonly Button _btnRangeSticks;
    private readonly Button _btnCalGyro;
    private readonly Button _btnSave;
    private readonly Button _btnResetFactory;

    private readonly Timer _liveTimer;
    private readonly Timer _sampleTimer;

    private Joycon _target;
    private ushort[] _calLeft = { 0x780, 0x780, 0x800, 0x800, 0x780, 0x780 };
    private ushort[] _calRight = { 0x780, 0x780, 0x800, 0x800, 0x780, 0x780 };
    private float[] _imuBias = new float[6];
    private bool _hasStickLeft, _hasStickRight, _hasImu;

    private enum SampleMode { None, StickRange, GyroWait, GyroSample }
    private SampleMode _mode = SampleMode.None;
    private int _ticksRemaining;
    private ushort _lMinX, _lMaxX, _lMinY, _lMaxY;
    private ushort _rMinX, _rMaxX, _rMinY, _rMaxY;
    private readonly List<int> _gx = new(), _gy = new(), _gz = new(), _ax = new(), _ay = new(), _az = new();

    public CalibrateForm(Joycon preferred = null)
    {
        Text = Loc.T("cal_title");
        ClientSize = new Size(650, 500);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9f);
        Icon = Properties.Resources.betterjoyforcemu_icon;

        var lblSel = new Label { Text = Loc.Pick("Comando:", "Controller:"), Location = new Point(14, 15), AutoSize = true };
        _cmbController = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(88, 11), Size = new Size(340, 24) };
        _cmbController.SelectedIndexChanged += (_, _) => LoadSelectedController();

        _btnResetFactory = new Button { Text = Loc.Pick("Repor Fábrica (SPI)", "Factory Reset (SPI)"), Location = new Point(450, 10), Size = new Size(184, 28), UseVisualStyleBackColor = true };
        _btnResetFactory.Click += (_, _) =>
        {
            if (_target == null) return;
            if (!Confirm.Ask(this,
                    Loc.Pick("Repor a calibração de fábrica?", "Reset to factory calibration?"),
                    Loc.Pick("A calibração que fez para este comando (centros, alcance e giroscópio) é apagada.",
                        "The calibration you made for this controller (centres, range and gyro) is deleted."),
                    Loc.Pick("Repor", "Reset"))) return;
            _target.ResetCalibrationToFactory();
            LoadSelectedController();
            _lblStatus.Text = Loc.Pick("Calibração reposta para valores de fábrica (SPI).", "Calibration reset to factory values (SPI).");
        };

        var grpSticks = new GroupBox { Text = Loc.Pick("1. Analógicos e Deadzone", "1. Sticks and Deadzone"), Location = new Point(14, 46), Size = new Size(620, 280) };

        _picLeft = new PictureBox { Location = new Point(22, 24), Size = new Size(146, 146), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        _picRight = new PictureBox { Location = new Point(200, 24), Size = new Size(146, 146), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        _picLeft.Paint += (_, e) => DrawStickCal(e.Graphics, _picLeft.ClientSize, _target?.GetStick(), (ushort)_tbDzLeft.Value);
        _picRight.Paint += (_, e) => DrawStickCal(e.Graphics, _picRight.ClientSize, _target?.GetStick2(), (ushort)_tbDzRight.Value);

        _lblLeftVals = new Label { Location = new Point(22, 174), Size = new Size(146, 36), TextAlign = ContentAlignment.TopCenter };
        _lblRightVals = new Label { Location = new Point(200, 174), Size = new Size(146, 36), TextAlign = ContentAlignment.TopCenter };

        _btnCenterSticks = new Button { Text = Loc.Pick("1) Centrar Analógicos\r\n(Largar sticks e clicar)", "1) Center Sticks\r\n(Release sticks and click)"), Location = new Point(372, 26), Size = new Size(230, 44), UseVisualStyleBackColor = true };
        _btnCenterSticks.Click += (_, _) => CaptureStickCenters();

        _btnRangeSticks = new Button { Text = Loc.Pick("2) Calibrar Alcance (4s)\r\n(Rodar sticks nos limites)", "2) Calibrate Range (4s)\r\n(Rotate sticks to the edges)"), Location = new Point(372, 78), Size = new Size(230, 44), UseVisualStyleBackColor = true };
        _btnRangeSticks.Click += (_, _) => StartStickRangeSample();

        _lblDzLeft = new Label { Location = new Point(372, 134), Size = new Size(230, 18), Text = Loc.Pick("Deadzone Esquerda: 200", "Left Deadzone: 200") };
        _tbDzLeft = new TrackBar { Location = new Point(370, 152), Size = new Size(234, 35), Minimum = 0, Maximum = 800, TickFrequency = 100, Value = 200 };
        _tbDzLeft.ValueChanged += (_, _) => _lblDzLeft.Text = Loc.Pick($"Deadzone Esquerda: {_tbDzLeft.Value}", $"Left Deadzone: {_tbDzLeft.Value}");

        _lblDzRight = new Label { Location = new Point(372, 194), Size = new Size(230, 18), Text = Loc.Pick("Deadzone Direita: 200", "Right Deadzone: 200") };
        _tbDzRight = new TrackBar { Location = new Point(370, 212), Size = new Size(234, 35), Minimum = 0, Maximum = 800, TickFrequency = 100, Value = 200 };
        _tbDzRight.ValueChanged += (_, _) => _lblDzRight.Text = Loc.Pick($"Deadzone Direita: {_tbDzRight.Value}", $"Right Deadzone: {_tbDzRight.Value}");

        grpSticks.Controls.AddRange(new Control[]
        {
            _picLeft, _picRight, _lblLeftVals, _lblRightVals,
            _btnCenterSticks, _btnRangeSticks, _lblDzLeft, _tbDzLeft, _lblDzRight, _tbDzRight
        });

        var grpGyro = new GroupBox { Text = Loc.Pick("2. Giroscópio e Acelerómetro", "2. Gyroscope and Accelerometer"), Location = new Point(14, 332), Size = new Size(620, 82) };
        _btnCalGyro = new Button
        {
            Text = Loc.Pick("Calibrar Giroscópio (Manter comando plano 3s)", "Calibrate Gyro (Keep controller flat 3s)"),
            Location = new Point(16, 26),
            Size = new Size(340, 38),
            UseVisualStyleBackColor = true
        };
        _btnCalGyro.Click += (_, _) => StartGyroCalibration();

        var btnRecenter = new Button { Text = Loc.Pick("Recentrar Gyro Agora", "Recenter Gyro Now"), Location = new Point(372, 26), Size = new Size(230, 38), UseVisualStyleBackColor = true };
        btnRecenter.Click += (_, _) => { _target?.RecenterGyro(); _lblStatus.Text = Loc.Pick("Giroscópio recentrado.", "Gyro recentered."); };

        grpGyro.Controls.AddRange(new Control[] { _btnCalGyro, btnRecenter });

        _lblStatus = new Label
        {
            Location = new Point(14, 422),
            Size = new Size(620, 24),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 95, 185),
            Text = Loc.Pick("Pronto para calibrar.", "Ready to calibrate.")
        };

        _btnSave = new Button
        {
            Text = Loc.Pick("Guardar e Aplicar Calibração", "Save and Apply Calibration"),
            Location = new Point(332, 454),
            Size = new Size(200, 34),
            BackColor = Color.FromArgb(0, 110, 210),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _btnSave.FlatAppearance.BorderSize = 0;
        _btnSave.Click += (_, _) => SaveCalibration();

        var btnClose = new Button { Text = Loc.T("close"), Location = new Point(540, 454), Size = new Size(94, 34), UseVisualStyleBackColor = true };
        btnClose.Click += (_, _) => Close();

        Controls.AddRange(new Control[]
        {
            lblSel, _cmbController, _btnResetFactory, grpSticks, grpGyro, _lblStatus, _btnSave, btnClose
        });

        PopulateControllers(preferred);

        _liveTimer = new Timer { Interval = 33 };
        _liveTimer.Tick += LiveTick;
        _liveTimer.Start();

        _sampleTimer = new Timer { Interval = 100 };
        _sampleTimer.Tick += SampleTick;

        FormClosing += (_, _) => { _liveTimer.Stop(); _sampleTimer.Stop(); };
    }

    private sealed class ControllerChoice
    {
        public Joycon Joycon { get; init; }
        public override string ToString() => $"{Joycon.DisplayName} [{(Joycon.IsBluetooth ? "BT" : "USB")}] - {Joycon.PadMacAddress}";
    }

    private void PopulateControllers(Joycon preferred)
    {
        _cmbController.Items.Clear();
        if (Program.mgr == null) return;
        foreach (Joycon jc in Program.mgr.j.ToArray())
        {
            var item = new ControllerChoice { Joycon = jc };
            _cmbController.Items.Add(item);
            if (preferred == jc) _cmbController.SelectedItem = item;
        }
        if (_cmbController.SelectedIndex == -1 && _cmbController.Items.Count > 0)
        {
            _cmbController.SelectedIndex = 0;
        }
    }

    private void LoadSelectedController()
    {
        _target = (_cmbController.SelectedItem as ControllerChoice)?.Joycon;
        if (_target == null)
        {
            _lblStatus.Text = Loc.T("cal_need_one");
            return;
        }

        JoyconTelemetry t = _target.GetTelemetry();
        _calLeft = (ushort[])t.StickCalLeft.Clone();
        _calRight = (ushort[])t.StickCalRight.Clone();
        _tbDzLeft.Value = Math.Clamp((int)t.DeadzoneLeft, _tbDzLeft.Minimum, _tbDzLeft.Maximum);
        _tbDzRight.Value = Math.Clamp((int)t.DeadzoneRight, _tbDzRight.Minimum, _tbDzRight.Maximum);

        ControllerCalibration saved = ProfileManager.GetCalibration(_target.serial_number);
        if (saved != null)
        {
            _hasStickLeft = saved.HasStickLeft;
            _hasStickRight = saved.HasStickRight;
            _hasImu = saved.HasImuBias;
            if (saved.ImuBias?.Length == 6) Array.Copy(saved.ImuBias, _imuBias, 6);
        }
    }

    private void CaptureStickCenters()
    {
        if (_target == null) return;
        ushort[] rawL = _target.GetRawStickPrecal(false);
        ushort[] rawR = _target.GetRawStickPrecal(true);
        _calLeft[2] = rawL[0]; _calLeft[3] = rawL[1];
        _calRight[2] = rawR[0]; _calRight[3] = rawR[1];
        _hasStickLeft = true;
        _hasStickRight = _target.isPro;
        ApplyLive();
        _lblStatus.Text = Loc.Pick($"Centros gravados: Esq=({rawL[0]}, {rawL[1]}) Dir=({rawR[0]}, {rawR[1]}).", $"Centers saved: L=({rawL[0]}, {rawL[1]}) R=({rawR[0]}, {rawR[1]}).");
    }

    private void StartStickRangeSample()
    {
        if (_target == null || _mode != SampleMode.None) return;
        ushort[] rawL = _target.GetRawStickPrecal(false);
        ushort[] rawR = _target.GetRawStickPrecal(true);
        _lMinX = _lMaxX = rawL[0]; _lMinY = _lMaxY = rawL[1];
        _rMinX = _rMaxX = rawR[0]; _rMinY = _rMaxY = rawR[1];
        _mode = SampleMode.StickRange;
        _ticksRemaining = 40; // 4 seconds at 100ms
        SetActionButtonsEnabled(false);
        _sampleTimer.Start();
    }

    private void StartGyroCalibration()
    {
        if (_target == null || _mode != SampleMode.None) return;
        _gx.Clear(); _gy.Clear(); _gz.Clear();
        _ax.Clear(); _ay.Clear(); _az.Clear();
        _mode = SampleMode.GyroWait;
        _ticksRemaining = 30; // 3 seconds countdown
        SetActionButtonsEnabled(false);
        _sampleTimer.Start();
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        _btnCenterSticks.Enabled = enabled;
        _btnRangeSticks.Enabled = enabled;
        _btnCalGyro.Enabled = enabled;
        _btnSave.Enabled = enabled;
    }

    private void LiveTick(object sender, EventArgs e)
    {
        if (_target == null || _target.state <= Joycon.state_.DROPPED) return;
        ushort[] rawL = _target.GetRawStickPrecal(false);
        ushort[] rawR = _target.GetRawStickPrecal(true);
        float[] sl = _target.GetStick();
        float[] sr = _target.GetStick2();
        _lblLeftVals.Text = Loc.Pick($"Esq: ({sl[0]:F2}, {sl[1]:F2})\r\nADC: {rawL[0]}, {rawL[1]}", $"L: ({sl[0]:F2}, {sl[1]:F2})\r\nADC: {rawL[0]}, {rawL[1]}");
        _lblRightVals.Text = Loc.Pick($"Dir: ({sr[0]:F2}, {sr[1]:F2})\r\nADC: {rawR[0]}, {rawR[1]}", $"R: ({sr[0]:F2}, {sr[1]:F2})\r\nADC: {rawR[0]}, {rawR[1]}");
        _picLeft.Invalidate();
        _picRight.Invalidate();
    }

    private void SampleTick(object sender, EventArgs e)
    {
        if (_target == null)
        {
            _sampleTimer.Stop();
            _mode = SampleMode.None;
            SetActionButtonsEnabled(true);
            return;
        }

        if (_mode == SampleMode.StickRange)
        {
            ushort[] l = _target.GetRawStickPrecal(false);
            ushort[] r = _target.GetRawStickPrecal(true);
            _lMinX = Math.Min(_lMinX, l[0]); _lMaxX = Math.Max(_lMaxX, l[0]);
            _lMinY = Math.Min(_lMinY, l[1]); _lMaxY = Math.Max(_lMaxY, l[1]);
            _rMinX = Math.Min(_rMinX, r[0]); _rMaxX = Math.Max(_rMaxX, r[0]);
            _rMinY = Math.Min(_rMinY, r[1]); _rMaxY = Math.Max(_rMaxY, r[1]);

            _ticksRemaining--;
            _lblStatus.Text = Loc.Pick($"Rode os dois analógicos em círculos completos... {(_ticksRemaining / 10.0):F1}s", $"Rotate both sticks in full circles... {(_ticksRemaining / 10.0):F1}s");
            if (_ticksRemaining <= 0)
            {
                _sampleTimer.Stop();
                _mode = SampleMode.None;
                _calLeft[0] = (ushort)Math.Max(200, _lMaxX - _calLeft[2]);
                _calLeft[1] = (ushort)Math.Max(200, _lMaxY - _calLeft[3]);
                _calLeft[4] = (ushort)Math.Max(200, _calLeft[2] - _lMinX);
                _calLeft[5] = (ushort)Math.Max(200, _calLeft[3] - _lMinY);
                _hasStickLeft = true;

                if (_target.isPro)
                {
                    _calRight[0] = (ushort)Math.Max(200, _rMaxX - _calRight[2]);
                    _calRight[1] = (ushort)Math.Max(200, _rMaxY - _calRight[3]);
                    _calRight[4] = (ushort)Math.Max(200, _calRight[2] - _rMinX);
                    _calRight[5] = (ushort)Math.Max(200, _calRight[3] - _rMinY);
                    _hasStickRight = true;
                }

                ApplyLive();
                SetActionButtonsEnabled(true);
                _lblStatus.Text = Loc.Pick("Alcance dos analógicos calibrado!", "Stick range calibrated!");
            }
        }
        else if (_mode == SampleMode.GyroWait)
        {
            _ticksRemaining--;
            _lblStatus.Text = Loc.F("cal_flat", Math.Ceiling(_ticksRemaining / 10.0));
            if (_ticksRemaining <= 0)
            {
                _mode = SampleMode.GyroSample;
                _ticksRemaining = 25; // 2.5s sampling
                _lblStatus.Text = Loc.T("cal_running");
            }
        }
        else if (_mode == SampleMode.GyroSample)
        {
            var (acc, gyr) = _target.GetRawImu();
            _ax.Add(acc[0]); _ay.Add(acc[1]); _az.Add(acc[2]);
            _gx.Add(gyr[0]); _gy.Add(gyr[1]); _gz.Add(gyr[2]);
            _ticksRemaining--;
            if (_ticksRemaining <= 0)
            {
                _sampleTimer.Stop();
                _mode = SampleMode.None;
                _imuBias[0] = (float)Median(_gx);
                _imuBias[1] = (float)Median(_gy);
                _imuBias[2] = (float)Median(_gz);
                _imuBias[3] = (float)Median(_ax);
                _imuBias[4] = (float)Median(_ay);
                _imuBias[5] = (float)Median(_az) - 4010f;
                _hasImu = true;
                ApplyLive();
                SetActionButtonsEnabled(true);
                _lblStatus.Text = Loc.Pick("Giroscópio e acelerómetro calibrados!", "Gyroscope and accelerometer calibrated!");
            }
        }
    }

    private void ApplyLive()
    {
        if (_target == null) return;
        _target.ApplyCalibration(BuildCalibrationObject());
    }

    private ControllerCalibration BuildCalibrationObject() => new()
    {
        ControllerId = string.IsNullOrWhiteSpace(_target.serial_number) ? _target.PadMacAddress.ToString() : _target.serial_number,
        HasStickLeft = _hasStickLeft,
        StickLeftCal = (ushort[])_calLeft.Clone(),
        DeadzoneLeft = (ushort)_tbDzLeft.Value,
        HasStickRight = _hasStickRight,
        StickRightCal = (ushort[])_calRight.Clone(),
        DeadzoneRight = (ushort)_tbDzRight.Value,
        HasImuBias = _hasImu,
        ImuBias = (float[])_imuBias.Clone()
    };

    private void SaveCalibration()
    {
        if (_target == null) return;
        var cal = BuildCalibrationObject();
        _target.ApplyCalibration(cal);
        ProfileManager.SaveCalibration(cal);
        _lblStatus.Text = Loc.T("cal_done");
    }

    private static double Median(List<int> list)
    {
        if (list.Count == 0) return 0;
        var sorted = list.OrderBy(x => x).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : 0.5 * (sorted[n / 2 - 1] + sorted[n / 2]);
    }

    private static void DrawStickCal(Graphics g, Size sz, float[] stick, ushort dz)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = Math.Min(sz.Width, sz.Height) - 16;
        int cx = sz.Width / 2;
        int cy = sz.Height / 2;
        g.DrawEllipse(Pens.Silver, cx - d / 2, cy - d / 2, d, d);
        g.DrawLine(Pens.Gainsboro, cx - d / 2, cy, cx + d / 2, cy);
        g.DrawLine(Pens.Gainsboro, cx, cy - d / 2, cx, cy + d / 2);

        float dzR = Math.Clamp(dz / 2048f, 0f, 0.8f) * (d / 2f);
        if (dzR > 1f)
        {
            using var b = new SolidBrush(Color.FromArgb(40, 255, 165, 0));
            g.FillEllipse(b, cx - dzR, cy - dzR, dzR * 2, dzR * 2);
        }

        float sx = stick != null ? Math.Clamp(stick[0], -1f, 1f) : 0f;
        float sy = stick != null ? Math.Clamp(stick[1], -1f, 1f) : 0f;
        g.FillEllipse(Brushes.DodgerBlue, cx + sx * (d / 2f) - 5, cy - sy * (d / 2f) - 5, 10, 10);
    }
}
