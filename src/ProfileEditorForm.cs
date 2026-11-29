using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>
/// Visual editor for one <see cref="ControllerProfile"/>: output mode, A/B X/Y swap, rumble, gyro, deadzone,
/// Capture/Home Windows actions and the apps that auto-activate the profile. Works on a clone, so nothing
/// changes until "Guardar" is pressed.
/// </summary>
public sealed class ProfileEditorForm : Form
{
    private sealed record Choice(string Label, string Value)
    {
        public override string ToString() => Label;
    }

    private static readonly Choice[] OutputModes =
    {
        new("Xbox 360 (XInput)", nameof(VirtualOutputMode.Xbox360)),
        new("DualShock 4 (PS4/PS5)", nameof(VirtualOutputMode.DualShock4)),
        new(Loc.Pick("Só Motion UDP (Cemu/Yuzu)", "Motion UDP only (Cemu/Yuzu)"), nameof(VirtualOutputMode.MotionUdpOnly)),
    };

    private static readonly Choice[] GyroModes =
    {
        new(Loc.Pick("Desligado", "Off"), "false"),
        new(Loc.Pick("Rato", "Mouse"), "mouse"),
        new(Loc.Pick("Stick esquerdo", "Left stick"), "joy_left"),
        new(Loc.Pick("Stick direito", "Right stick"), "joy_right"),
    };

    // Button indices follow Joycon.Button.
    private static readonly Choice[] GyroButtons =
    {
        new(Loc.Pick("Sempre ativo", "Always on"), "0"),
        new("L", "joy_" + (int)Joycon.Button.SHOULDER_1),
        new("ZL", "joy_" + (int)Joycon.Button.SHOULDER_2),
        new("R", "joy_" + (int)Joycon.Button.SHOULDER2_1),
        new("ZR", "joy_" + (int)Joycon.Button.SHOULDER2_2),
        new(Loc.Pick("Clique stick esquerdo", "Left stick click"), "joy_" + (int)Joycon.Button.STICK),
        new(Loc.Pick("Clique stick direito", "Right stick click"), "joy_" + (int)Joycon.Button.STICK2),
    };

    private const int LabelX = 12, FieldX = 170, FieldW = 260, RowH = 30;

    private readonly ControllerProfile _working;
    private readonly bool _isNew;

    private readonly TextBox _txtName = new() { Width = FieldW };
    private readonly TextBox _txtDesc = new() { Width = FieldW };
    private readonly ComboBox _cmbOutput = NewCombo();
    private readonly CheckBox _chkSwapAB = new() { Text = Loc.Pick("Trocar A/B", "Swap A/B"), AutoSize = true };
    private readonly CheckBox _chkSwapXY = new() { Text = Loc.Pick("Trocar X/Y", "Swap X/Y"), AutoSize = true };
    private readonly CheckBox _chkRumble = new() { Text = Loc.Pick("Ativar vibração", "Enable rumble"), AutoSize = true };
    private readonly NumericUpDown _numLow = new() { Minimum = 40, Maximum = 626, Width = 62 };
    private readonly NumericUpDown _numHigh = new() { Minimum = 80, Maximum = 1253, Width = 62 };
    private readonly ComboBox _cmbGyro = NewCombo();
    private readonly ComboBox _cmbGyroBtn = NewCombo();
    private readonly CheckBox _chkGyroToggle = new() { Text = Loc.Pick("Botão alterna (toggle) em vez de manter", "Button toggles instead of hold"), AutoSize = true };
    private readonly CheckBox _chkGyroSliders = new() { Text = Loc.Pick("Giroscópio nos gatilhos analógicos", "Gyro on analog triggers"), AutoSize = true };
    private readonly NumericUpDown _numDeadzone = new() { Minimum = -1, Maximum = 4000, Width = 80 };
    private readonly ComboBox _cmbCapture = NewCombo();
    private readonly ComboBox _cmbHome = NewCombo();
    private readonly TextBox _txtApps = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = FieldW, Height = 70 };

    public ControllerProfile Result { get; private set; }

    /// <param name="source">Profile to edit (a clone is edited), or null to create a new one.</param>
    public ProfileEditorForm(ControllerProfile source)
    {
        _isNew = source == null;
        _working = source?.Clone() ?? new ControllerProfile { Id = "", Name = Loc.Pick("Novo Perfil", "New Profile") };

        Text = _isNew ? Loc.Pick("Novo Perfil", "New Profile") : Loc.Pick($"Editar Perfil — {_working.Name}", $"Edit Profile — {_working.Name}");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildLayout();
        LoadFromProfile(_working);
    }

    private static ComboBox NewCombo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = FieldW };

    private void BuildLayout()
    {
        int y = 12;
        AddRow(ref y, Loc.Pick("Nome:", "Name:"), _txtName);
        AddRow(ref y, Loc.Pick("Descrição:", "Description:"), _txtDesc);
        AddRow(ref y, Loc.Pick("Modo de saída:", "Output mode:"), _cmbOutput);
        AddRow(ref y, Loc.Pick("Botões:", "Buttons:"), Flow(_chkSwapAB, _chkSwapXY));
        AddRow(ref y, Loc.Pick("Vibração:", "Rumble:"), Flow(_chkRumble, new Label { Text = Loc.Pick("Baixa Hz", "Low Hz"), AutoSize = true, Padding = new Padding(0, 4, 0, 0) },
            _numLow, new Label { Text = Loc.Pick("Alta Hz", "High Hz"), AutoSize = true, Padding = new Padding(0, 4, 0, 0) }, _numHigh));
        AddRow(ref y, Loc.Pick("Giroscópio:", "Gyro:"), _cmbGyro);
        AddRow(ref y, Loc.Pick("Ativar giroscópio com:", "Activate gyro with:"), _cmbGyroBtn);
        AddRow(ref y, "", _chkGyroToggle);
        AddRow(ref y, "", _chkGyroSliders);
        AddRow(ref y, Loc.Pick("Zona morta (-1 = auto):", "Deadzone (-1 = auto):"), _numDeadzone);
        AddRow(ref y, Loc.Pick("Botão Capture:", "Capture button:"), _cmbCapture);
        AddRow(ref y, Loc.Pick("Botão Home:", "Home button:"), _cmbHome);

        AddLabel(y, Loc.Pick("Auto-ativar nestas apps\r\n(uma por linha, ex.: Cemu.exe):", "Auto-activate in these apps\r\n(one per line, e.g. Cemu.exe):"));
        _txtApps.Location = new Point(FieldX, y);
        Controls.Add(_txtApps);
        var btnBrowse = new Button { Text = Loc.Pick("Procurar .exe…", "Browse .exe…"), Location = new Point(FieldX + FieldW + 6, y), Size = new Size(110, 26) };
        btnBrowse.Click += (_, _) => BrowseForApp();
        Controls.Add(btnBrowse);
        y += _txtApps.Height + 10;

        var btnRemap = new Button { Text = Loc.Pick("Remapear botões (avançado)…", "Remap buttons (advanced)…"), Location = new Point(FieldX, y), Size = new Size(FieldW, 28) };
        btnRemap.Click += (_, _) =>
        {
            using var remap = new Reassign();
            remap.ShowDialog(this);
        };
        Controls.Add(btnRemap);
        y += 40;

        var btnSave = new Button { Text = Loc.Pick("Guardar", "Save"), Location = new Point(FieldX, y), Size = new Size(84, 30), DialogResult = DialogResult.None };
        btnSave.Click += (_, _) => Save(asCopy: false);
        var btnSaveAs = new Button { Text = Loc.Pick("Guardar como…", "Save as…"), Location = new Point(FieldX + 90, y), Size = new Size(100, 30) };
        btnSaveAs.Click += (_, _) => Save(asCopy: true);
        var btnCancel = new Button { Text = Loc.Pick("Cancelar", "Cancel"), Location = new Point(FieldX + 196, y), Size = new Size(84, 30), DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { btnSave, btnSaveAs, btnCancel });
        AcceptButton = btnSave;
        CancelButton = btnCancel;

        ClientSize = new Size(FieldX + FieldW + 130, y + 44);
    }

    private void AddRow(ref int y, string label, Control field)
    {
        if (!string.IsNullOrEmpty(label)) AddLabel(y, label);
        field.Location = new Point(FieldX, y);
        Controls.Add(field);
        // A FlowLayoutPanel reports its default 100 px height until laid out: use its preferred size instead.
        int height = field is FlowLayoutPanel flow ? flow.GetPreferredSize(Size.Empty).Height : field.Height;
        y += Math.Max(RowH, height + 6);
    }

    /// <summary>Field labels wrap inside the label column instead of running under the field.</summary>
    private void AddLabel(int y, string text) =>
        Controls.Add(new Label
        {
            Text = text,
            Location = new Point(LabelX, y + 3),
            AutoSize = true,
            MaximumSize = new Size(FieldX - LabelX - 6, 0)
        });

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private void LoadFromProfile(ControllerProfile p)
    {
        _txtName.Text = p.Name;
        _txtDesc.Text = p.Description;
        SelectChoice(_cmbOutput, OutputModes, p.OutputMode.ToString());
        _chkSwapAB.Checked = p.SwapAB;
        _chkSwapXY.Checked = p.SwapXY;
        _chkRumble.Checked = p.EnableRumble;
        _numLow.Value = Math.Clamp(p.LowFreqRumble, (int)_numLow.Minimum, (int)_numLow.Maximum);
        _numHigh.Value = Math.Clamp(p.HighFreqRumble, (int)_numHigh.Minimum, (int)_numHigh.Maximum);
        SelectChoice(_cmbGyro, GyroModes, p.GyroToJoyOrMouse ?? "false");
        SelectChoice(_cmbGyroBtn, GyroButtons, p.ActiveGyroButton ?? "0");
        _chkGyroToggle.Checked = p.GyroHoldToggle;
        _chkGyroSliders.Checked = p.GyroAnalogSliders;
        _numDeadzone.Value = Math.Clamp(p.DeadzoneOverride, (int)_numDeadzone.Minimum, (int)_numDeadzone.Maximum);
        FillActions(_cmbCapture, p.CaptureMapping);
        FillActions(_cmbHome, p.HomeMapping);
        _txtApps.Text = string.Join(Environment.NewLine, p.AutoApps ?? new List<string>());
    }

    /// <summary>Selects the matching choice; keeps unknown values (e.g. hand-edited JSON) as an extra entry.</summary>
    private static void SelectChoice(ComboBox combo, IEnumerable<Choice> choices, string value)
    {
        combo.Items.Clear();
        foreach (Choice c in choices) combo.Items.Add(c);
        Choice match = combo.Items.Cast<Choice>().FirstOrDefault(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            match = new Choice(Loc.Pick($"Personalizado ({value})", $"Custom ({value})"), value);
            combo.Items.Add(match);
        }
        combo.SelectedItem = match;
    }

    private static void FillActions(ComboBox combo, string code)
    {
        combo.Items.Clear();
        foreach (WindowsAction a in WindowsActions.Catalog) combo.Items.Add(a);
        WindowsAction current = WindowsActions.Find(code);
        if (!combo.Items.Contains(current)) combo.Items.Add(current);
        combo.SelectedItem = current;
    }

    private void BrowseForApp()
    {
        using var ofd = new OpenFileDialog { Filter = Loc.Pick("Aplicações (*.exe)|*.exe", "Applications (*.exe)|*.exe"), Title = Loc.Pick("Escolher jogo ou aplicação", "Choose game or application") };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        string exe = Path.GetFileName(ofd.FileName);
        List<string> apps = ParseApps();
        if (!apps.Any(a => AutoProfileService.MatchesApp(a, exe))) apps.Add(exe);
        _txtApps.Text = string.Join(Environment.NewLine, apps);
    }

    private List<string> ParseApps() =>
        _txtApps.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private ControllerProfile BuildFromFields(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Description = _txtDesc.Text.Trim(),
        OutputMode = Enum.Parse<VirtualOutputMode>(((Choice)_cmbOutput.SelectedItem).Value),
        SwapAB = _chkSwapAB.Checked,
        SwapXY = _chkSwapXY.Checked,
        EnableRumble = _chkRumble.Checked,
        LowFreqRumble = (int)_numLow.Value,
        HighFreqRumble = (int)_numHigh.Value,
        GyroToJoyOrMouse = ((Choice)_cmbGyro.SelectedItem).Value,
        ActiveGyroButton = ((Choice)_cmbGyroBtn.SelectedItem).Value,
        GyroHoldToggle = _chkGyroToggle.Checked,
        GyroAnalogSliders = _chkGyroSliders.Checked,
        DeadzoneOverride = (int)_numDeadzone.Value,
        CaptureMapping = ((WindowsAction)_cmbCapture.SelectedItem).Code,
        HomeMapping = ((WindowsAction)_cmbHome.SelectedItem).Code,
        AutoApps = ParseApps()
    };

    private void Save(bool asCopy)
    {
        string name = _txtName.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, Loc.Pick("Indique um nome para o perfil.", "Enter a name for the profile."), Loc.Pick("Perfil", "Profile"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            if (asCopy || _isNew || string.IsNullOrWhiteSpace(_working.Id))
            {
                if (asCopy && string.Equals(name, _working.Name, StringComparison.OrdinalIgnoreCase)) name += " (cópia)";
                Result = ProfileManager.SaveCustomProfile(name, BuildFromFields("", name));
            }
            else
            {
                Result = ProfileManager.SaveProfile(BuildFromFields(_working.Id, name));
            }
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, Loc.Pick("Erro ao guardar perfil", "Error saving profile"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
