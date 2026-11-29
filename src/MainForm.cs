using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterJoyForCemu.Controller;
using BetterJoyForCemu.Properties;

namespace BetterJoyForCemu;

public class MainForm : Form
{
    public bool allowCalibration = AppSettings.GetBool("AllowCalibration", false);
    public List<Button> con;
    public List<Button> loc;
    public List<Label> statusBadges;
    public bool calibrate;
    public List<KeyValuePair<string, float[]>> caliData;

    public List<int> xG = new();
    public List<int> yG = new();
    public List<int> zG = new();
    public List<int> xA = new();
    public List<int> yA = new();
    public List<int> zA = new();

    public bool shakeInputEnabled = AppSettings.GetBool("EnableShakeInput", false);
    public float shakeSesitivity = AppSettings.GetFloat("ShakeInputSensitivity", 10f);
    public float shakeDelay = AppSettings.GetFloat("ShakeInputDelay", 200f);

    private readonly bool toRumble = AppSettings.GetBool("EnableRumble", true);
    private readonly bool showAsXInput = AppSettings.GetBool("ShowAsXInput", true);
    private readonly bool showAsDS4 = AppSettings.GetBool("ShowAsDS4", false);
    private readonly bool doNotRejoin = AppSettings.GetBool("DoNotRejoinJoycons", false);

    public TextBox console;
    public NotifyIcon notifyIcon;

    private readonly Label _lblBtStatus;
    private readonly Label _lblVigemStatus;
    private readonly Label _lblUdpStatus;
    private readonly Label _lblHidHideStatus;

    private readonly ComboBox _cmbProfiles;
    private readonly CheckBox _autoProfilesBox;
    private readonly CheckBox _autoHideBox;
    private readonly CheckBox _startWithWindowsBox;
    private AutoProfileService _autoProfiles;
    private System.Windows.Forms.Timer _statusTimer;
    private const int StatusRefreshMs = 10000;
    private readonly HashSet<string> _knownConflicts = new(StringComparer.OrdinalIgnoreCase);
    private SyncModeWatcher _syncWatcher;
    private BluetoothDeviceEntry _pendingSync;
    private readonly Label _lblProfileDesc;
    private readonly ComboBox _cmbInactivity;

    private readonly CheckBox passiveScanBox;
    private readonly CheckBox startInTrayBox;
    private readonly Button btn_bluetooth;
    private readonly Button btn_reassign_open;
    private readonly Button btn_open3rdP;
    private readonly Button AutoCalibrate;
    private readonly Button btn_hidhide;
    private readonly Button btn_powerOffAll;
    private readonly Button btn_clearLog;

    private readonly Panel rightPanel;
    private readonly TableLayoutPanel settingsTable;
    private readonly Label foldLbl;
    private readonly ToolTip btnTip = new();
    private readonly ContextMenuStrip _slotMenu = new();

    private readonly Button[] _conButtons = new Button[4];
    private readonly Button[] _locButtons = new Button[4];
    private readonly Button[] _infoButtons = new Button[4];
    private readonly Button[] _offButtons = new Button[4];
    private readonly Label[] _badgeLabels = new Label[4];

    private Joycon _contextTarget;
    private bool _suppressProfileEvent;

    public MainForm()
    {
        caliData = new List<KeyValuePair<string, float[]>>
        {
            new("0", new float[] { 0f, 0f, 0f, -710f, 0f, 0f })
        };

        Text = Loc.T("app_title");
        Icon = Resources.betterjoyforcemu_icon;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.FromArgb(247, 249, 252);

        // Status strip at top
        var statusBar = new Panel
        {
            Location = new Point(12, 8),
            Size = new Size(456, 26),
            BackColor = Color.FromArgb(234, 240, 248)
        };
        _lblBtStatus = new Label { Location = new Point(6, 5), Size = new Size(146, 16), Font = new Font("Segoe UI", 8f, FontStyle.Bold), AutoEllipsis = true };
        _lblVigemStatus = new Label { Location = new Point(156, 5), Size = new Size(84, 16), Font = new Font("Segoe UI", 8f, FontStyle.Bold), AutoEllipsis = true };
        _lblUdpStatus = new Label { Location = new Point(244, 5), Size = new Size(120, 16), Font = new Font("Segoe UI", 8f), AutoEllipsis = true };
        _lblHidHideStatus = new Label { Location = new Point(368, 5), Size = new Size(84, 16), Font = new Font("Segoe UI", 8f), AutoEllipsis = true, Cursor = Cursors.Hand };
        _lblHidHideStatus.Click += (_, _) => MessageBox.Show(this,
            ConflictDetector.BuildReport(ConflictDetector.FindRunningConflicts()),
            "Diagnóstico de conflitos", MessageBoxButtons.OK, MessageBoxIcon.Information);
        statusBar.Controls.AddRange(new Control[] { _lblBtStatus, _lblVigemStatus, _lblUdpStatus, _lblHidHideStatus });

        // Profile selector bar
        var profileBox = new Panel
        {
            Location = new Point(12, 38),
            Size = new Size(456, 50),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        var lblProf = new Label { Text = Loc.T("profile_lbl"), Location = new Point(8, 7), AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
        _cmbProfiles = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(56, 4), Size = new Size(180, 23) };
        _cmbProfiles.SelectedIndexChanged += (_, _) => OnProfileSelected();

        var btnEditProfile = new Button { Text = "Editar", Location = new Point(240, 4), Size = new Size(58, 23), UseVisualStyleBackColor = true };
        btnEditProfile.Click += (_, _) => EditSelectedProfile();

        var btnSaveProfile = new Button { Text = Loc.T("profile_save"), Location = new Point(302, 4), Size = new Size(72, 23), UseVisualStyleBackColor = true };
        btnSaveProfile.Click += (_, _) => SaveCurrentAsCustomProfile();

        var btnLoadProfile = new Button { Text = Loc.T("profile_import"), Location = new Point(378, 4), Size = new Size(72, 23), UseVisualStyleBackColor = true };
        btnLoadProfile.Click += (_, _) => ImportProfileFromFile();

        _lblProfileDesc = new Label
        {
            Location = new Point(8, 29),
            Size = new Size(440, 16),
            Font = new Font("Segoe UI", 7.8f),
            ForeColor = Color.FromArgb(80, 92, 110),
            AutoEllipsis = true
        };
        profileBox.Controls.AddRange(new Control[] { lblProf, _cmbProfiles, btnEditProfile, btnSaveProfile, btnLoadProfile, _lblProfileDesc });

        // Connected controllers group
        var conCntrls = new GroupBox
        {
            Text = Loc.T("connected_controllers"),
            Location = new Point(12, 94),
            Size = new Size(456, 156)
        };

        for (int i = 0; i < 4; i++)
        {
            int x = 10 + i * 110;
            var cb = new Button
            {
                Location = new Point(x, 20),
                Size = new Size(102, 62),
                BackgroundImage = Resources.cross,
                BackgroundImageLayout = ImageLayout.Zoom,
                Enabled = false,
                TabStop = false,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White
            };
            cb.FlatAppearance.BorderColor = Color.FromArgb(210, 218, 228);
            cb.MouseUp += ConButton_MouseUp;
            btnTip.SetToolTip(cb, Loc.T("con_tooltip"));
            _conButtons[i] = cb;

            var badge = new Label
            {
                Location = new Point(x, 84),
                Size = new Size(102, 18),
                Text = "--",
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(110, 120, 135),
                BackColor = Color.FromArgb(236, 240, 245)
            };
            _badgeLabels[i] = badge;

            var lb = new Button
            {
                Location = new Point(x, 104),
                Size = new Size(50, 22),
                Text = Loc.T("locate"),
                Font = new Font("Segoe UI", 7.8f),
                UseVisualStyleBackColor = true,
                Tag = cb
            };
            lb.Click += locBtnClickAsync;
            _locButtons[i] = lb;

            var infoBtn = new Button
            {
                Location = new Point(x + 52, 104),
                Size = new Size(50, 22),
                Text = Loc.T("info_short"),
                Font = new Font("Segoe UI", 7.8f),
                Enabled = false,
                UseVisualStyleBackColor = true
            };
            int slotIdx = i;
            infoBtn.Click += (_, _) =>
            {
                if (_conButtons[slotIdx].Tag is Joycon jc) new ControllerInfoForm(jc).Show(this);
            };
            _infoButtons[i] = infoBtn;

            var offBtn = new Button
            {
                Location = new Point(x, 128),
                Size = new Size(102, 21),
                Text = Loc.T("poweroff_short"),
                Font = new Font("Segoe UI", 7.8f),
                Enabled = false,
                BackColor = Color.FromArgb(245, 225, 225),
                ForeColor = Color.FromArgb(145, 35, 35),
                FlatStyle = FlatStyle.Flat
            };
            offBtn.FlatAppearance.BorderColor = Color.FromArgb(225, 190, 190);
            offBtn.Click += (_, _) =>
            {
                if (_conButtons[slotIdx].Tag is Joycon jc)
                {
                    jc.PowerOff();
                    Program.mgr?.TriggerCleanUp();
                }
            };
            _offButtons[i] = offBtn;

            conCntrls.Controls.AddRange(new Control[] { cb, badge, lb, infoBtn, offBtn });
        }

        con = new List<Button>(_conButtons);
        loc = new List<Button>(_locButtons);
        statusBadges = new List<Label>(_badgeLabels);

        // Context menu for slots
        var miInfo = new ToolStripMenuItem(Loc.T("ctx_info"));
        miInfo.Click += (_, _) => { if (_contextTarget != null) new ControllerInfoForm(_contextTarget).Show(this); };
        var miLocate = new ToolStripMenuItem(Loc.T("ctx_locate"));
        miLocate.Click += async (_, _) =>
        {
            if (_contextTarget != null)
            {
                _contextTarget.SetRumble(160f, 320f, 1f);
                await Task.Delay(300);
                _contextTarget.SetRumble(160f, 320f, 0f);
            }
        };
        var miSplit = new ToolStripMenuItem(Loc.T("ctx_split_join"));
        miSplit.Click += (_, _) =>
        {
            if (_contextTarget != null && _contextTarget.PadId >= 0 && _contextTarget.PadId < con.Count)
            {
                conBtnClick(con[_contextTarget.PadId], EventArgs.Empty);
            }
        };
        var miRecenter = new ToolStripMenuItem(Loc.T("ctx_recenter_gyro"));
        miRecenter.Click += (_, _) =>
        {
            _contextTarget?.RecenterGyro();
            AppendTextBox("Gyro recentered.\r\n");
        };
        var miCal = new ToolStripMenuItem(Loc.T("ctx_calibrate"));
        miCal.Click += (_, _) => { if (_contextTarget != null) new CalibrateForm(_contextTarget).ShowDialog(this); };
        var miPowerOff = new ToolStripMenuItem(Loc.T("ctx_poweroff"));
        miPowerOff.Click += (_, _) =>
        {
            _contextTarget?.PowerOff();
            Program.mgr?.TriggerCleanUp();
        };

        _slotMenu.Items.AddRange(new ToolStripItem[] { miInfo, miLocate, miSplit, miRecenter, miCal, new ToolStripSeparator(), miPowerOff });

        // Action Buttons Row
        btn_bluetooth = new Button
        {
            Location = new Point(12, 256),
            Size = new Size(84, 26),
            Text = Loc.T("bluetooth_btn"),
            BackColor = Color.FromArgb(0, 110, 210),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold)
        };
        btn_bluetooth.FlatAppearance.BorderSize = 0;
        btn_bluetooth.Click += (_, _) =>
        {
            using var btForm = new BluetoothForm();
            btForm.ShowDialog(this);
        };
        btnTip.SetToolTip(btn_bluetooth, Loc.T("open_bt_tooltip"));

        AutoCalibrate = new Button { Location = new Point(100, 256), Size = new Size(74, 26), Text = Loc.T("calibrate"), UseVisualStyleBackColor = true };
        AutoCalibrate.Click += (_, _) => new CalibrateForm().ShowDialog(this);

        btn_reassign_open = new Button { Location = new Point(178, 256), Size = new Size(66, 26), Text = Loc.T("map_buttons"), UseVisualStyleBackColor = true };
        btn_reassign_open.Click += (_, _) => new Reassign().ShowDialog(this);

        btn_open3rdP = new Button { Location = new Point(248, 256), Size = new Size(74, 26), Text = Loc.T("add_controllers"), UseVisualStyleBackColor = true };
        btn_open3rdP.Click += (_, _) => new _3rdPartyControllers().ShowDialog(this);

        btn_hidhide = new Button { Location = new Point(326, 256), Size = new Size(56, 26), Text = Loc.T("hidhide_btn"), UseVisualStyleBackColor = true };
        btn_hidhide.Click += (_, _) => HidHideHelper.LaunchGuiOrDownloadPage();

        btn_powerOffAll = new Button
        {
            Location = new Point(386, 256),
            Size = new Size(82, 26),
            Text = Loc.T("poweroff_all"),
            BackColor = Color.FromArgb(195, 55, 55),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold)
        };
        btn_powerOffAll.FlatAppearance.BorderSize = 0;
        btn_powerOffAll.Click += (_, _) => Program.mgr?.PowerOffAll();

        console = new TextBox
        {
            Location = new Point(12, 288),
            Size = new Size(456, 98),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.White,
            Font = new Font("Consolas", 8.5f)
        };

        passiveScanBox = new CheckBox
        {
            Location = new Point(12, 392),
            AutoSize = true,
            Checked = true,
            Text = Loc.T("passive_scan"),
            UseVisualStyleBackColor = true
        };
        passiveScanBox.CheckedChanged += (_, _) =>
        {
            Config.SetValue("ProgressiveScan", passiveScanBox.Checked ? "1" : "0");
            Config.Save();
        };

        startInTrayBox = new CheckBox
        {
            Location = new Point(136, 392),
            AutoSize = true,
            Text = Loc.T("start_in_tray"),
            UseVisualStyleBackColor = true
        };
        startInTrayBox.CheckedChanged += (_, _) =>
        {
            Config.SetValue("StartInTray", startInTrayBox.Checked ? "1" : "0");
            Config.Save();
        };

        _autoProfilesBox = new CheckBox
        {
            Location = new Point(12, 416),
            AutoSize = true,
            Text = "Auto-perfis por jogo",
            Checked = AppSettings.GetBool("AutoProfiles", true),
            UseVisualStyleBackColor = true
        };
        btnTip.SetToolTip(_autoProfilesBox, "Troca de perfil ao focar um jogo listado no perfil (Editar → Auto-ativar nestas apps).");
        _autoProfilesBox.CheckedChanged += (_, _) =>
        {
            AppSettings.SetAndSave("AutoProfiles", _autoProfilesBox.Checked.ToString().ToLowerInvariant());
            if (_autoProfiles != null) _autoProfiles.Enabled = _autoProfilesBox.Checked;
        };

        _autoHideBox = new CheckBox
        {
            Location = new Point(150, 416),
            AutoSize = true,
            Text = "Ocultar comando (HidHide)",
            Checked = AppSettings.GetBool("AutoHideWithHidHide", false),
            UseVisualStyleBackColor = true
        };
        btnTip.SetToolTip(_autoHideBox, "Esconde o comando físico de outras apps (Steam, jogos) para evitar input duplicado. " +
                                        "Requer HidHide e normalmente executar o BetterJoy como administrador.");
        _autoHideBox.CheckedChanged += (_, _) =>
        {
            if (_autoHideBox.Checked && !HidHideHelper.IsInstalled())
            {
                MessageBox.Show(this, "O HidHide não está instalado. Use o botão HidHide para o descarregar.",
                    "HidHide", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _autoHideBox.Checked = false;
                return;
            }
            AppSettings.SetAndSave("AutoHideWithHidHide", _autoHideBox.Checked.ToString().ToLowerInvariant());
            if (!_autoHideBox.Checked) Task.Run(HidHideHelper.UnhideAll);
            AppendTextBox(_autoHideBox.Checked
                ? "Ocultação HidHide ligada: aplica-se aos comandos ligados a partir de agora.\r\n"
                : "Ocultação HidHide desligada: comandos voltaram a estar visíveis.\r\n");
            if (_autoHideBox.Checked && !Elevation.IsAdministrator()) OfferRestartAsAdministrator();
        };

        _startWithWindowsBox = new CheckBox
        {
            Location = new Point(12, 440),
            AutoSize = true,
            Text = "Arrancar com o Windows (na bandeja)",
            Checked = StartupManager.IsEnabled(),
            UseVisualStyleBackColor = true
        };
        _startWithWindowsBox.CheckedChanged += (_, _) =>
        {
            string err = StartupManager.SetEnabled(_startWithWindowsBox.Checked);
            if (err != null)
            {
                MessageBox.Show(this, err, "Arranque com o Windows", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var btnNotifications = new Button { Text = "Notificações ▾", Location = new Point(12, 464), Size = new Size(110, 24), UseVisualStyleBackColor = true };
        ContextMenuStrip notificationsMenu = BuildNotificationsMenu();
        btnNotifications.Click += (_, _) => notificationsMenu.Show(btnNotifications, new Point(0, btnNotifications.Height));
        btnTip.SetToolTip(btnNotifications, "Escolher que notificações do Windows o BetterJoy mostra.");

        var lblTheme = new Label { Text = "Tema:", Location = new Point(300, 442), AutoSize = true, Font = new Font("Segoe UI", 8.2f) };
        var cmbTheme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(342, 438), Size = new Size(126, 22), Font = new Font("Segoe UI", 8f) };
        cmbTheme.Items.AddRange(new object[] { "Automático (Windows)", "Claro", "Escuro" });
        cmbTheme.SelectedIndex = (int)ThemeManager.Setting;
        cmbTheme.SelectedIndexChanged += (_, _) => ThemeManager.Setting = (AppTheme)cmbTheme.SelectedIndex;

        var lblInact = new Label { Text = Loc.T("inactivity_lbl"), Location = new Point(252, 393), AutoSize = true, Font = new Font("Segoe UI", 8.2f) };
        _cmbInactivity = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(328, 390), Size = new Size(76, 22), Font = new Font("Segoe UI", 8f) };
        _cmbInactivity.Items.AddRange(new object[] { Loc.T("inactivity_never"), "5 min", "10 min", "15 min", "30 min" });
        _cmbInactivity.SelectedIndex = AppSettings.GetInt("PowerOffInactivity", -1) switch
        {
            5 => 1,
            10 => 2,
            15 => 3,
            30 => 4,
            _ => 0
        };
        _cmbInactivity.SelectedIndexChanged += (_, _) =>
        {
            int mins = _cmbInactivity.SelectedIndex switch { 1 => 5, 2 => 10, 3 => 15, 4 => 30, _ => -1 };
            AppSettings.SetAndSave("PowerOffInactivity", mins.ToString());
            Program.mgr?.SetInactivityTimeoutAll(mins);
        };

        btn_clearLog = new Button
        {
            Location = new Point(410, 389),
            Size = new Size(58, 23),
            Text = Loc.T("clear_log"),
            UseVisualStyleBackColor = true
        };
        btn_clearLog.Click += (_, _) => console.Clear();

        foldLbl = new Label
        {
            Location = new Point(474, 8),
            Size = new Size(18, 452),
            Text = ">",
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.FromArgb(234, 240, 248),
            Cursor = Cursors.Hand
        };
        btnTip.SetToolTip(foldLbl, Loc.T("config_title"));
        foldLbl.Click += (_, _) =>
        {
            rightPanel.Visible = !rightPanel.Visible;
            foldLbl.Text = rightPanel.Visible ? "<" : ">";
        };

        // Collapsible right config drawer
        rightPanel = new Panel
        {
            Location = new Point(496, 8),
            Size = new Size(340, 404),
            Visible = false,
            Padding = new Padding(4)
        };

        var groupBox1 = new GroupBox
        {
            Text = Loc.T("config_title"),
            Location = new Point(2, 0),
            Size = new Size(334, 362)
        };

        settingsTable = new TableLayoutPanel
        {
            Location = new Point(6, 20),
            Size = new Size(322, 334),
            AutoScroll = true,
            ColumnCount = 2
        };
        settingsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
        settingsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
        BuildSettingsGrid();

        groupBox1.Controls.Add(settingsTable);

        var settingsApply = new Button
        {
            Text = Loc.T("apply_restart"),
            Location = new Point(196, 368),
            Size = new Size(140, 28),
            UseVisualStyleBackColor = true
        };
        settingsApply.Click += settingsApply_Click;

        rightPanel.Controls.AddRange(new Control[] { groupBox1, settingsApply });

        // Tray icon
        var contextMenu = new ContextMenuStrip();
        var powerOffTrayItem = new ToolStripMenuItem(Loc.T("poweroff_all"));
        powerOffTrayItem.Click += (_, _) => Program.mgr?.PowerOffAll();
        var exitItem = new ToolStripMenuItem(Loc.T("exit"));
        exitItem.Click += (_, _) =>
        {
            try
            {
                Program.Stop();
                Close();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                AppLog.Error("Exit", ex);
                Environment.Exit(1);
            }
        };
        contextMenu.Items.AddRange(new ToolStripItem[] { powerOffTrayItem, new ToolStripSeparator(), exitItem });

        notifyIcon = new NotifyIcon
        {
            Icon = Resources.betterjoyforcemu_icon,
            Text = "BetterJoy Bluetooth",
            BalloonTipTitle = "BetterJoy",
            BalloonTipText = Loc.T("tray_tip"),
            ContextMenuStrip = contextMenu,
            Visible = true
        };
        notifyIcon.MouseDoubleClick += (_, _) => ShowFromTray();

        Controls.AddRange(new Control[]
        {
            statusBar, profileBox, conCntrls, btn_bluetooth, AutoCalibrate, btn_reassign_open,
            btn_open3rdP, btn_hidhide, btn_powerOffAll, console, passiveScanBox, startInTrayBox,
            _autoProfilesBox, _autoHideBox, _startWithWindowsBox, btnNotifications, lblTheme, cmbTheme, lblInact, _cmbInactivity, btn_clearLog, foldLbl, rightPanel
        });

        Padding = new Padding(0, 0, 8, 8);
        Load += MainForm_Load;
        Resize += MainForm_Resize;
        FormClosing += MainForm_FormClosing;
    }

    private void PopulateProfilesDropdown()
    {
        _suppressProfileEvent = true;
        try
        {
            _cmbProfiles.Items.Clear();
            foreach (var p in ProfileManager.GetAllProfiles())
            {
                _cmbProfiles.Items.Add(p);
                if (ProfileManager.ActiveProfile != null && p.Id == ProfileManager.ActiveProfile.Id)
                {
                    _cmbProfiles.SelectedItem = p;
                }
            }
            if (_cmbProfiles.SelectedItem is ControllerProfile active)
            {
                _lblProfileDesc.Text = active.Description;
            }
        }
        finally
        {
            _suppressProfileEvent = false;
        }
    }

    /// <summary>Activates a profile chosen outside the dropdown (controller combo, auto-profiles) and syncs the UI.</summary>
    public void ActivateProfileFromController(ControllerProfile profile, bool persist = true)
    {
        if (profile == null) return;
        ProfileManager.SelectProfile(profile, persist);
        RefreshProfilesUi();
    }

    /// <summary>Reloads the profile dropdown (after edits, imports or external switches).</summary>
    public void RefreshProfilesUi()
    {
        PopulateProfilesDropdown();
        _lblProfileDesc.Text = ProfileManager.ActiveProfile?.Description ?? "";
    }

    private void OnProfileSelected()
    {
        if (_suppressProfileEvent) return;
        if (_cmbProfiles.SelectedItem is ControllerProfile selected)
        {
            ProfileManager.SelectProfile(selected);
            _lblProfileDesc.Text = selected.Description;
            AppendTextBox($"Profile loaded: {selected.Name} ({selected.OutputMode})\r\n");
        }
    }

    private void EditSelectedProfile()
    {
        var selected = _cmbProfiles.SelectedItem as ControllerProfile ?? ProfileManager.ActiveProfile;
        using var editor = new ProfileEditorForm(selected);
        if (editor.ShowDialog(this) != DialogResult.OK || editor.Result == null) return;

        // Saving under a new name creates a new profile: make it the active one.
        if (selected == null || editor.Result.Id != selected.Id || ProfileManager.ActiveProfile?.Id == editor.Result.Id)
        {
            ProfileManager.SelectProfile(editor.Result);
        }
        RefreshProfilesUi();
        AppendTextBox($"Perfil guardado: {editor.Result.Name}\r\n");
    }

    private void SaveCurrentAsCustomProfile()
    {
        string name = PromptText("Guardar Perfil Personalizado", "Nome do novo perfil:", "Meu Perfil");
        if (string.IsNullOrWhiteSpace(name)) return;

        ControllerProfile baseProf = ProfileManager.ActiveProfile ?? new ControllerProfile();
        ControllerProfile saved = ProfileManager.SaveCustomProfile(name, baseProf);
        PopulateProfilesDropdown();
        AppendTextBox($"Saved custom profile: {saved.Name}\r\n");
    }

    private void ImportProfileFromFile()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "BetterJoy Profile (*.json)|*.json",
            Title = "Carregar Perfil de Comando"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ControllerProfile imported = ProfileManager.ImportProfile(ofd.FileName);
            ProfileManager.SelectProfile(imported);
            PopulateProfilesDropdown();
            AppendTextBox($"Imported & activated profile: {imported.Name}\r\n");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Erro ao importar perfil", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string PromptText(string title, string labelText, string defaultValue)
    {
        using var dlg = new Form
        {
            Text = title,
            ClientSize = new Size(340, 118),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent
        };
        var lbl = new Label { Text = labelText, Location = new Point(12, 12), AutoSize = true };
        var tb = new TextBox { Text = defaultValue, Location = new Point(12, 36), Size = new Size(314, 24) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(164, 76), Size = new Size(78, 28) };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Location = new Point(248, 76), Size = new Size(78, 28) };
        dlg.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        return dlg.ShowDialog() == DialogResult.OK ? tb.Text.Trim() : null;
    }

    private void BuildSettingsGrid()
    {
        settingsTable.Controls.Clear();
        settingsTable.RowCount = 0;

        var entries = AppSettings.GetAllEditableEntries();
        var size = new Size(145, 20);
        for (int i = 0; i < entries.Count; i++)
        {
            var kv = entries[i];
            settingsTable.RowCount++;
            settingsTable.Controls.Add(new Label
            {
                Text = kv.Key,
                TextAlign = ContentAlignment.BottomLeft,
                AutoEllipsis = true,
                Size = size
            }, 0, i);

            Control editor = kv.Value.Equals("true", StringComparison.OrdinalIgnoreCase) || kv.Value.Equals("false", StringComparison.OrdinalIgnoreCase)
                ? new CheckBox { Checked = bool.Parse(kv.Value), Size = size }
                : new TextBox { Text = kv.Value, Size = size };

            editor.MouseClick += cbBox_Changed;
            settingsTable.Controls.Add(editor, 1, i);
        }
    }

    private void ConButton_MouseUp(object sender, MouseEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not Joycon jc) return;
        if (e.Button == MouseButtons.Right)
        {
            _contextTarget = jc;
            _slotMenu.Show(btn, e.Location);
        }
        else if (e.Button == MouseButtons.Left)
        {
            conBtnClick(btn, EventArgs.Empty);
        }
    }

    public void RefreshStatusSummary()
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(RefreshStatusSummary));
            return;
        }

        var radio = BluetoothManager.GetLocalRadioInfo();
        if (radio.Available)
        {
            _lblBtStatus.Text = Loc.F("bt_status_ok", radio.Name);
            _lblBtStatus.ForeColor = Color.FromArgb(0, 105, 195);
        }
        else
        {
            _lblBtStatus.Text = Loc.T("bt_status_off");
            _lblBtStatus.ForeColor = Color.FromArgb(165, 55, 55);
        }

        bool vigemOk = Program.emClient != null;
        _lblVigemStatus.Text = Loc.T(vigemOk ? "vigem_ok" : "vigem_missing");
        _lblVigemStatus.ForeColor = vigemOk ? Color.FromArgb(25, 125, 55) : Color.FromArgb(175, 50, 50);

        bool udpOk = Program.server != null && Program.server.IsRunning;
        _lblUdpStatus.Text = udpOk
            ? Loc.F("udp_on", AppSettings.GetString("IP", "127.0.0.1"), AppSettings.GetString("Port", "26760"))
            : Loc.T("udp_off");

        // The last status slot shows conflicts when there are any (click for details), HidHide state otherwise.
        IReadOnlyList<InputConflict> conflicts = ConflictDetector.FindRunningConflicts();
        foreach (InputConflict c in conflicts)
        {
            // Notify only for apps that started since the last check (not on every refresh).
            if (_knownConflicts.Add(c.ProcessName)) Notifications.ConflictDetected(c.DisplayName);
        }
        _knownConflicts.RemoveWhere(name => !conflicts.Any(c => c.ProcessName == name));
        if (conflicts.Count > 0)
        {
            _lblHidHideStatus.Text = ConflictDetector.ShortLabel(conflicts);
            _lblHidHideStatus.ForeColor = Color.FromArgb(200, 110, 0);
            btnTip.SetToolTip(_lblHidHideStatus, "Clique para ver como resolver: " +
                string.Join(", ", conflicts.Select(c => c.DisplayName)));
        }
        else
        {
            bool hidHide = HidHideHelper.IsInstalled();
            _lblHidHideStatus.Text = hidHide ? "HidHide: OK" : "HidHide: --";
            _lblHidHideStatus.ForeColor = hidHide ? Color.FromArgb(25, 125, 55) : Color.FromArgb(110, 115, 125);
            btnTip.SetToolTip(_lblHidHideStatus, "Clique para diagnóstico de conflitos e drivers.");
        }

        // Only labels whose colour was just (re)set above; adapting the same colour twice would wash it out.
        foreach (Label status in new[] { _lblBtStatus, _lblVigemStatus, _lblHidHideStatus })
        {
            status.ForeColor = ThemeManager.Readable(status.ForeColor);
        }
    }

    public void AssignControllerSlot(Joycon joycon, ushort prodId)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => AssignControllerSlot(joycon, prodId)));
            return;
        }

        for (int i = 0; i < con.Count; i++)
        {
            Button b = con[i];
            if (!b.Enabled)
            {
                b.Tag = joycon;
                b.Enabled = true;
                _infoButtons[i].Enabled = true;
                _offButtons[i].Enabled = true;
                b.BackgroundImage = prodId switch
                {
                    0x2006 => Resources.jc_left_s,
                    0x2007 => Resources.jc_right_s,
                    0x2009 => Resources.pro,
                    0x2017 => Resources.snes,
                    _ => Resources.pro
                };
                loc[i].Tag = b;
                UpdateControllerCard(joycon);
                break;
            }
        }
    }

    public void ClearControllerSlot(Joycon joycon)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => ClearControllerSlot(joycon)));
            return;
        }

        for (int i = 0; i < con.Count; i++)
        {
            Button b = con[i];
            if (b.Tag == joycon)
            {
                b.Tag = null;
                b.Enabled = false;
                _infoButtons[i].Enabled = false;
                _offButtons[i].Enabled = false;
                b.BackColor = Color.White;
                b.BackgroundImage = Resources.cross;
                statusBadges[i].Text = "--";
                statusBadges[i].ForeColor = Color.FromArgb(110, 120, 135);
                statusBadges[i].BackColor = Color.FromArgb(236, 240, 245);
                btnTip.SetToolTip(b, Loc.T("con_tooltip"));
                break;
            }
        }
    }

    public void UpdateControllerCard(Joycon joycon)
    {
        if (joycon == null || IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => UpdateControllerCard(joycon)));
            return;
        }

        for (int i = 0; i < con.Count; i++)
        {
            Button b = con[i];
            if (b.Tag != joycon) continue;

            if (!joycon.isPro && !joycon.isSnes)
            {
                b.BackgroundImage = joycon.other != null
                    ? (joycon.isLeft ? Resources.jc_left : Resources.jc_right)
                    : (joycon.isLeft ? Resources.jc_left_s : Resources.jc_right_s);
            }

            b.BackColor = joycon.battery switch
            {
                4 => Color.FromArgb(214, 245, 222),
                3 => Color.FromArgb(222, 245, 220),
                2 => Color.FromArgb(248, 246, 206),
                1 => Color.FromArgb(255, 232, 198),
                0 => Color.FromArgb(255, 214, 214),
                _ => Color.White
            };

            string transport = joycon.IsBluetooth ? "BT" : "USB";
            string chg = joycon.IsCharging ? "⚡" : "";
            string pct = joycon.battery >= 0 ? $"{joycon.BatteryPercent}%" : "...";
            statusBadges[i].Text = $"{transport} • {chg}{pct}";
            statusBadges[i].ForeColor = Color.White;
            statusBadges[i].BackColor = joycon.IsBluetooth
                ? Color.FromArgb(0, 110, 210)
                : Color.FromArgb(34, 139, 74);

            string fw = string.IsNullOrEmpty(joycon.FirmwareVersion) ? "" : $"\r\nFW: {joycon.FirmwareVersion}";
            string tp = joycon.IsThirdParty ? " (3rd-Party)" : "";
            btnTip.SetToolTip(b, $"{joycon.DisplayName}{tp}\r\n{transport} • {chg}{pct}\r\nMAC: {joycon.PadMacAddress}{fw}\r\nPerfil: {joycon.ActiveProfileName}\r\n{Loc.T("con_tooltip")}");
            break;
        }
    }

    public void ShowLowBatteryToast(Joycon joycon)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => ShowLowBatteryToast(joycon)));
            return;
        }
        notifyIcon.Visible = true;
        notifyIcon.BalloonTipText = Loc.F("low_battery", joycon.PadId + 1, joycon.DisplayName, joycon.BatteryPercent);
        notifyIcon.ShowBalloonTip(2000);
    }

    private void HideToTray()
    {
        WindowState = FormWindowState.Minimized;
        notifyIcon.Visible = true;
        notifyIcon.ShowBalloonTip(1500);
        ShowInTaskbar = false;
        Hide();
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        ShowInTaskbar = true;
        Icon = Resources.betterjoyforcemu_icon;
    }

    private void MainForm_Resize(object sender, EventArgs e)
    {
        if (WindowState == FormWindowState.Minimized)
        {
            HideToTray();
        }
    }

    private void MainForm_Load(object sender, EventArgs e)
    {
        Config.Init(caliData);
        Program.Start();
        PopulateProfilesDropdown();
        RefreshStatusSummary();

        _autoProfiles = new AutoProfileService(this) { Enabled = _autoProfilesBox.Checked };

        _syncWatcher = new SyncModeWatcher();
        _syncWatcher.ControllerFound += dev => BeginInvoke(new Action(() => OnSyncModeController(dev)));
        notifyIcon.BalloonTipClicked += (_, _) =>
        {
            if (_pendingSync == null) return;
            BluetoothDeviceEntry dev = _pendingSync;
            _pendingSync = null;
            ShowFromTray();
            OfferPairing(dev);
        };

        // Conflicting apps (Steam, DS4Windows...) can start at any time: re-check the status bar periodically.
        _statusTimer = new System.Windows.Forms.Timer { Interval = StatusRefreshMs };
        _statusTimer.Tick += (_, _) =>
        {
            RefreshStatusSummary();
            BatteryTracker.SampleAll();
        };
        _statusTimer.Start();
        IReadOnlyList<InputConflict> startupConflicts = ConflictDetector.FindRunningConflicts();
        if (startupConflicts.Count > 0)
        {
            AppendTextBox("Aviso: apps que podem causar input duplicado: " +
                          string.Join(", ", startupConflicts.Select(c => c.DisplayName)) +
                          " (clique no aviso na barra de estado).\r\n");
        }

        AppLog.UiMessage += AppendTextBox;
        Notifications.Raised += ShowNotification;
        ThemeManager.Install();
        StartupManager.RefreshPathIfEnabled();

        passiveScanBox.Checked = Config.IntValue("ProgressiveScan") == 1;
        startInTrayBox.Checked = Config.IntValue("StartInTray") == 1;
        if (Config.IntValue("StartInTray") == 1 || Program.StartedMinimized)
        {
            HideToTray();
        }
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        try
        {
            _autoProfiles?.Dispose();
            _statusTimer?.Dispose();
            _syncWatcher?.Dispose();
            notifyIcon.Visible = false;
            notifyIcon.Dispose();
            Program.Stop();
        }
        catch (Exception ex)
        {
            // Shutting down anyway: record it, never block closing the window.
            AppLog.Error("FormClosing", ex);
        }
    }

    private const int BalloonTimeoutMs = 5000;

    /// <summary>Shows a notification as a Windows notification (tray balloon / toast) and logs it.</summary>
    private void ShowNotification(AppNotification n)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action<AppNotification>(ShowNotification), n);
            return;
        }
        ToolTipIcon icon = n.Kind switch
        {
            NotifyKind.Error => ToolTipIcon.Error,
            NotifyKind.Warning => ToolTipIcon.Warning,
            _ => ToolTipIcon.Info
        };
        notifyIcon.ShowBalloonTip(BalloonTimeoutMs, n.Title, n.Text, icon);
        AppendTextBox($"[{n.Title}] {n.Text}\r\n");
    }

    /// <summary>HidHide only lets BetterJoy whitelist itself and cloak devices when elevated.</summary>
    private void OfferRestartAsAdministrator()
    {
        DialogResult answer = MessageBox.Show(this,
            "Para ocultar o comando de outras apps, o HidHide precisa que o BetterJoy corra como administrador.\r\n\r\n" +
            "Reiniciar o BetterJoy como administrador agora?",
            "HidHide", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        if (Elevation.TryRestartAsAdministrator(out string error))
        {
            Program.Stop();
            Close();
            Environment.Exit(0);
        }
        else
        {
            AppendTextBox($"HidHide: {error}\r\n");
        }
    }

    private void OnSyncModeController(BluetoothDeviceEntry dev)
    {
        AppendTextBox($"[BT] Comando em modo Sync encontrado: {dev.Name} ({dev.FormattedMac})\r\n");
        if (Visible && WindowState != FormWindowState.Minimized)
        {
            OfferPairing(dev);
            return;
        }
        // In the tray: notify; clicking the notification opens the window and offers pairing.
        _pendingSync = dev;
        Notifications.SyncModeController(dev.Name);
    }

    private async void OfferPairing(BluetoothDeviceEntry dev)
    {
        DialogResult answer = MessageBox.Show(this,
            $"\"{dev.Name}\" está em modo Sync perto deste PC.\r\n\r\nEmparelhar agora? (desligue o cabo USB do comando)",
            "Novo comando encontrado", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        IntPtr hwnd = Handle;
        AppendTextBox($"[BT] A emparelhar {dev.Name}…\r\n");
        var (ok, msg) = await Task.Run(() => BluetoothManager.PairAndConnect(dev.Address, hwnd));
        AppendTextBox($"[BT] {dev.Name}: {msg}\r\n");
        Notifications.PairingResult(dev.Name, ok, msg);
        if (ok)
        {
            await Task.Run(() => Program.mgr?.CheckForNewControllers());
        }
        else
        {
            _syncWatcher?.Forget(dev.Address);
        }
    }

    private ContextMenuStrip BuildNotificationsMenu()
    {
        var menu = new ContextMenuStrip();
        (string Key, string Label, bool Default)[] options =
        {
            (Notifications.BatteryKey, "Bateria fraca / carregada", true),
            (Notifications.ConnectionKey, "Comando ligado / desligado / emparelhado", true),
            (Notifications.ConflictsKey, "Apps em conflito (Steam, DS4Windows…)", true),
            (Notifications.ProfileKey, "Troca de perfil", false),
        };
        foreach (var (key, label, def) in options)
        {
            var item = new ToolStripMenuItem(label) { CheckOnClick = true, Checked = AppSettings.GetBool(key, def) };
            item.CheckedChanged += (_, _) => AppSettings.SetAndSave(key, item.Checked.ToString().ToLowerInvariant());
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        var sync = new ToolStripMenuItem("Detetar comandos em modo Sync (oferecer emparelhamento)")
        {
            CheckOnClick = true,
            Checked = AppSettings.GetBool(SyncModeWatcher.SettingKey, true)
        };
        sync.CheckedChanged += (_, _) => AppSettings.SetAndSave(SyncModeWatcher.SettingKey, sync.Checked.ToString().ToLowerInvariant());
        menu.Items.Add(sync);
        var test = new ToolStripMenuItem("Testar notificação");
        test.Click += (_, _) => ShowNotification(new AppNotification("BetterJoy", "As notificações estão a funcionar.", NotifyKind.Info));
        menu.Items.Add(test);
        return menu;
    }

    public void AppendTextBox(string value)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(AppendTextBox), value);
        }
        else
        {
            if (console.TextLength > 24000) console.Clear();
            console.AppendText(value);
        }
    }

    public async void locBtnClickAsync(object sender, EventArgs e)
    {
        if (sender is Button btn && btn.Tag is Button conBtn && conBtn.Tag is Joycon jc)
        {
            jc.SetRumble(160f, 320f, 1f);
            await Task.Delay(300);
            jc.SetRumble(160f, 320f, 0f);
        }
    }

    public void conBtnClick(object sender, EventArgs e)
    {
        if (sender is not Button button || button.Tag is not Joycon joycon) return;

        if (joycon.other == null && !joycon.isPro)
        {
            bool changed = false;
            if (Program.mgr.j.Count == 1 || doNotRejoin)
            {
                joycon.other = joycon;
                changed = true;
            }
            else
            {
                foreach (Joycon item in Program.mgr.j.ToArray())
                {
                    if (item.isPro || item.isLeft == joycon.isLeft || item == joycon || item.other != null) continue;
                    joycon.other = item;
                    item.other = joycon;

                    joycon.out_xbox?.Disconnect();
                    joycon.out_xbox = null;
                    joycon.out_ds4?.Disconnect();
                    joycon.out_ds4 = null;

                    UpdateControllerCard(item);
                    changed = true;
                    break;
                }
            }
            if (changed) UpdateControllerCard(joycon);
        }
        else if (joycon.other != null && !joycon.isPro)
        {
            Joycon partner = joycon.other;
            ReenableViGEm(joycon);
            ReenableViGEm(partner);
            partner.other = null;
            joycon.other = null;
            UpdateControllerCard(joycon);
            UpdateControllerCard(partner);
        }
    }

    private void ReenableViGEm(Joycon v)
    {
        if (Program.emClient == null) return;
        ControllerProfile effective = ProfileManager.GetProfileFor(v.serial_number);
        if (effective != null)
        {
            v.ApplyProfile(effective);
            return;
        }
        if (showAsXInput && v.out_xbox == null)
        {
            v.out_xbox = new OutputControllerXbox360();
            if (toRumble) v.out_xbox.FeedbackReceived += v.ReceiveRumble;
            v.out_xbox.Connect();
        }
        if (showAsDS4 && v.out_ds4 == null)
        {
            v.out_ds4 = new OutputControllerDualShock4();
            if (toRumble) v.out_ds4.FeedbackReceived += v.Ds4_FeedbackReceived;
            v.out_ds4.Connect();
        }
    }

    private void cbBox_Changed(object sender, EventArgs e)
    {
        var pos = settingsTable.GetPositionFromControl(sender as Control);
        if (pos.Row < 0) return;
        Control valCtrl = settingsTable.GetControlFromPosition(1, pos.Row);
        string key = settingsTable.GetControlFromPosition(0, pos.Row)?.Text;
        if (string.IsNullOrEmpty(key) || valCtrl == null) return;

        string newVal = valCtrl switch
        {
            CheckBox cb => cb.Checked.ToString().ToLowerInvariant(),
            TextBox tb => tb.Text.Trim(),
            _ => null
        };
        if (newVal == null) return;

        if (!AppSettings.SetAndSave(key, newVal))
        {
            AppendTextBox("Error writing app settings.\r\n");
            return;
        }

        if (key == "HomeLEDOn")
        {
            bool homeLight = newVal.Equals("true", StringComparison.OrdinalIgnoreCase);
            foreach (Joycon item in Program.mgr.j.ToArray())
            {
                item.SetHomeLight(homeLight);
            }
        }
    }

    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVNODES_CHANGED = 0x0007;
    private const int DBT_DEVICEARRIVAL = 0x8000;

    /// <summary>
    /// Windows broadcasts device-tree changes to every top-level window: trigger a (debounced) controller scan
    /// right away instead of waiting for the next periodic scan.
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DEVICECHANGE)
        {
            int evt = (int)m.WParam;
            if (evt == DBT_DEVNODES_CHANGED || evt == DBT_DEVICEARRIVAL)
            {
                Program.mgr?.NotifyDeviceChange();
            }
        }
        base.WndProc(ref m);
    }

    private void settingsApply_Click(object sender, EventArgs e)
    {
        var updates = new List<KeyValuePair<string, string>>();
        for (int i = 0; i < settingsTable.RowCount; i++)
        {
            string key = settingsTable.GetControlFromPosition(0, i)?.Text;
            Control valCtrl = settingsTable.GetControlFromPosition(1, i);
            if (string.IsNullOrEmpty(key) || valCtrl == null) continue;

            string val = valCtrl switch
            {
                CheckBox cb => cb.Checked.ToString().ToLowerInvariant(),
                TextBox tb => tb.Text.Trim(),
                _ => null
            };
            if (val != null) updates.Add(new KeyValuePair<string, string>(key, val));
        }

        if (!AppSettings.SaveBatch(updates))
        {
            AppendTextBox("Error writing app settings.\r\n");
            return;
        }

        try
        {
            Program.Stop();
            string exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            Environment.Exit(0);
        }
        catch
        {
            Application.Restart();
            Environment.Exit(0);
        }
    }

    public float[] activeCaliData(string serNum)
    {
        foreach (var kv in caliData)
        {
            if (kv.Key == serNum) return kv.Value;
        }
        return caliData[0].Value;
    }
}
