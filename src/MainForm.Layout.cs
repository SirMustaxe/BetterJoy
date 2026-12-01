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

/// <summary>Main window layout, built section by section from the constructor.</summary>
public partial class MainForm
{
    /// <summary>Top status strip: Bluetooth, ViGEm, UDP and HidHide/conflict state.</summary>
    private Panel BuildStatusBar()
    {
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
            Loc.Pick("Diagnóstico de conflitos", "Conflict diagnostics"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        statusBar.Controls.AddRange(new Control[] { _lblBtStatus, _lblVigemStatus, _lblUdpStatus, _lblHidHideStatus });
        return statusBar;
    }

    /// <summary>Profile bar: full-width profile list, description and Edit/Save/Load buttons.</summary>
    private Panel BuildProfileBar()
    {
        // Profile selector bar
        var profileBox = new Panel
        {
            Location = new Point(12, 38),
            Size = new Size(456, 50),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        var lblProf = new Label { Text = Loc.T("profile_lbl"), Location = new Point(8, 7), AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
        // Row 1: label + full-width profile list (long profile names fit). Row 2: description + buttons.
        _cmbProfiles = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(56, 3), Size = new Size(392, 23) };
        _cmbProfiles.SelectedIndexChanged += (_, _) => OnProfileSelected();

        var smallButtonFont = new Font("Segoe UI", 8f);
        var btnEditProfile = new Button { Text = Loc.Pick("Editar", "Edit"), Location = new Point(228, 25), Size = new Size(60, 22), Font = smallButtonFont, UseVisualStyleBackColor = true };
        btnEditProfile.Click += (_, _) => EditSelectedProfile();

        var btnSaveProfile = new Button { Text = Loc.T("profile_save"), Location = new Point(290, 25), Size = new Size(78, 22), Font = smallButtonFont, UseVisualStyleBackColor = true };
        btnSaveProfile.Click += (_, _) => SaveCurrentAsCustomProfile();

        var btnLoadProfile = new Button { Text = Loc.T("profile_import"), Location = new Point(370, 25), Size = new Size(78, 22), Font = smallButtonFont, UseVisualStyleBackColor = true };
        btnLoadProfile.Click += (_, _) => ImportProfileFromFile();

        _lblProfileDesc = new Label
        {
            Location = new Point(8, 29),
            Size = new Size(216, 16),
            Font = new Font("Segoe UI", 7.8f),
            ForeColor = Color.FromArgb(80, 92, 110),
            AutoEllipsis = true
        };
        profileBox.Controls.AddRange(new Control[] { lblProf, _cmbProfiles, btnEditProfile, btnSaveProfile, btnLoadProfile, _lblProfileDesc });
        // Long descriptions are cut with "…": show the full text on hover.
        _lblProfileDesc.TextChanged += (_, _) => btnTip.SetToolTip(_lblProfileDesc, _lblProfileDesc.Text);
        _lblBtStatus.TextChanged += (_, _) => btnTip.SetToolTip(_lblBtStatus, _lblBtStatus.Text);
        return profileBox;
    }

    /// <summary>The four controller slots (picture, badge, Locate/Info/Power-off buttons).</summary>
    private GroupBox BuildControllerSlots()
    {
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
                if (_conButtons[slotIdx].Tag is Joycon jc && Confirm.PowerOff(this, jc.DisplayName))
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
        return conCntrls;
    }

    /// <summary>Right-click menu of a controller slot.</summary>
    private void BuildSlotContextMenu()
    {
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
            AppendTextBox(Loc.Pick("Giroscópio recentrado.\r\n", "Gyro recentered.\r\n"));
        };
        var miCal = new ToolStripMenuItem(Loc.T("ctx_calibrate"));
        miCal.Click += (_, _) => { if (_contextTarget != null) new CalibrateForm(_contextTarget).ShowDialog(this); };
        var miPowerOff = new ToolStripMenuItem(Loc.T("ctx_poweroff"));
        miPowerOff.Click += (_, _) =>
        {
            if (_contextTarget == null || !Confirm.PowerOff(this, _contextTarget.DisplayName)) return;
            _contextTarget.PowerOff();
            Program.mgr?.TriggerCleanUp();
        };

        _slotMenu.Items.AddRange(new ToolStripItem[] { miInfo, miLocate, miSplit, miRecenter, miCal, new ToolStripSeparator(), miPowerOff });
    }

    /// <summary>Row of action buttons (Bluetooth, Calibrate, Map buttons, 3rd party, HidHide, Power off all).</summary>
    private void BuildActionButtons()
    {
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

        btn_hidhide = new Button { Location = new Point(326, 256), Size = new Size(62, 26), Text = Loc.T("hidhide_btn"), UseVisualStyleBackColor = true };
        btn_hidhide.Click += (_, _) => HidHideHelper.LaunchGuiOrDownloadPage();

        btn_powerOffAll = new Button
        {
            Location = new Point(392, 256),
            Size = new Size(76, 26),
            Text = Loc.T("poweroff_all"),
            BackColor = Color.FromArgb(195, 55, 55),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold)
        };
        btn_powerOffAll.FlatAppearance.BorderSize = 0;
        btn_powerOffAll.Click += (_, _) => PowerOffAllWithConfirmation();
    }

    /// <summary>Log box and the option rows below it (scan, features, auto power-off/theme, menus, Clear).</summary>
    private FlowLayoutPanel[] BuildLogAndOptions()
    {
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
            Text = Loc.Pick("Auto-perfis por jogo", "Auto-profiles per game"),
            Checked = AppSettings.GetBool("AutoProfiles", true),
            UseVisualStyleBackColor = true
        };
        btnTip.SetToolTip(_autoProfilesBox, Loc.Pick("Troca de perfil ao focar um jogo listado no perfil (Editar → Auto-ativar nestas apps).", "Switches profile when a game listed in a profile is focused (Edit → Auto-activate in these apps)."));
        _autoProfilesBox.CheckedChanged += (_, _) =>
        {
            AppSettings.SetAndSave("AutoProfiles", _autoProfilesBox.Checked.ToString().ToLowerInvariant());
            if (_autoProfiles != null) _autoProfiles.Enabled = _autoProfilesBox.Checked;
        };

        _autoHideBox = new CheckBox
        {
            Location = new Point(150, 416),
            AutoSize = true,
            Text = Loc.Pick("Ocultar comando (HidHide)", "Hide controller (HidHide)"),
            Checked = AppSettings.GetBool("AutoHideWithHidHide", false),
            UseVisualStyleBackColor = true
        };
        btnTip.SetToolTip(_autoHideBox, Loc.Pick("Esconde o comando físico de outras apps (Steam, jogos) para evitar input duplicado. ", "Hides the physical controller from other apps (Steam, games) to avoid double input. ") +
                                        Loc.Pick("Requer HidHide e normalmente executar o BetterJoy como administrador.", "Requires HidHide and usually running BetterJoy as administrator."));
        _autoHideBox.CheckedChanged += (_, _) =>
        {
            if (_autoHideBox.Checked && !HidHideHelper.IsInstalled())
            {
                MessageBox.Show(this, Loc.Pick("O HidHide não está instalado. Use o botão HidHide para o descarregar.", "HidHide is not installed. Use the HidHide button to download it."),
                    "HidHide", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _autoHideBox.Checked = false;
                return;
            }
            AppSettings.SetAndSave("AutoHideWithHidHide", _autoHideBox.Checked.ToString().ToLowerInvariant());
            if (!_autoHideBox.Checked) Task.Run(HidHideHelper.UnhideAll);
            AppendTextBox(_autoHideBox.Checked
                ? Loc.Pick("Ocultação HidHide ligada: aplica-se aos comandos ligados a partir de agora.\r\n", "HidHide hiding on: applies to controllers connected from now on.\r\n")
                : Loc.Pick("Ocultação HidHide desligada: comandos voltaram a estar visíveis.\r\n", "HidHide hiding off: controllers are visible again.\r\n"));
            if (_autoHideBox.Checked && !Elevation.IsAdministrator()) OfferRestartAsAdministrator();
        };

        _startWithWindowsBox = new CheckBox
        {
            Location = new Point(12, 440),
            AutoSize = true,
            Text = Loc.Pick("Arrancar com o Windows", "Start with Windows"),
            Checked = StartupManager.IsEnabled(),
            UseVisualStyleBackColor = true
        };
        btnTip.SetToolTip(_startWithWindowsBox, Loc.Pick("Abre o BetterJoy minimizado na bandeja quando o Windows arranca.",
            "Opens BetterJoy minimized to the tray when Windows starts."));
        _startWithWindowsBox.CheckedChanged += (_, _) =>
        {
            string err = StartupManager.SetEnabled(_startWithWindowsBox.Checked);
            if (err != null)
            {
                MessageBox.Show(this, err, Loc.Pick("Arranque com o Windows", "Start with Windows"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var btnBackup = new Button { Text = Loc.Pick("Cópia de segurança ▾", "Backup ▾"), Location = new Point(128, 464), Size = new Size(140, 24), UseVisualStyleBackColor = true };
        ContextMenuStrip backupMenu = BuildBackupMenu();
        btnBackup.Click += (_, _) => backupMenu.Show(btnBackup, new Point(0, btnBackup.Height));
        btnTip.SetToolTip(btnBackup, Loc.Pick("Guardar ou restaurar todas as definições, perfis e calibrações num só ficheiro.", "Save or restore all settings, profiles and calibrations in one file."));

        var btnNotifications = new Button { Text = Loc.Pick("Notificações ▾", "Notifications ▾"), Location = new Point(12, 464), Size = new Size(110, 24), UseVisualStyleBackColor = true };
        ContextMenuStrip notificationsMenu = BuildNotificationsMenu();
        btnNotifications.Click += (_, _) => notificationsMenu.Show(btnNotifications, new Point(0, btnNotifications.Height));
        btnTip.SetToolTip(btnNotifications, Loc.Pick("Escolher que notificações do Windows o BetterJoy mostra.", "Choose which Windows notifications BetterJoy shows."));

        var lblTheme = new Label { Text = Loc.Pick("Tema:", "Theme:"), Location = new Point(300, 442), AutoSize = true, Font = new Font("Segoe UI", 8.2f) };
        var cmbTheme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(342, 438), Size = new Size(126, 22), Font = new Font("Segoe UI", 8f) };
        cmbTheme.Items.AddRange(new object[] { Loc.Pick("Automático (Windows)", "Automatic (Windows)"), Loc.Pick("Claro", "Light"), Loc.Pick("Escuro", "Dark") });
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
            Program.sony?.SetInactivityTimeoutAll(mins);
        };

        btn_clearLog = new Button
        {
            Location = new Point(410, 465),
            Size = new Size(58, 24),
            Text = Loc.T("clear_log"),
            UseVisualStyleBackColor = true
        };
        btn_clearLog.Click += (_, _) => console.Clear();

        // Option rows below the log: flow layouts size themselves to the text, so longer Portuguese labels
        // never overlap the next control (the old fixed positions did).
        FlowLayoutPanel rowScan = MakeOptionRow(390, passiveScanBox, startInTrayBox, _startWithWindowsBox);
        FlowLayoutPanel rowFeatures = MakeOptionRow(414, _autoProfilesBox, _autoHideBox);
        FlowLayoutPanel rowChoices = MakeOptionRow(438, lblInact, _cmbInactivity, lblTheme, cmbTheme);
        FlowLayoutPanel rowMenus = MakeOptionRow(464, btnNotifications, btnBackup);
        rowMenus.Width = 396; // leave room for the "Clear" button on the right of this row
        _cmbInactivity.Width = 84;
        cmbTheme.Width = 150;
        lblTheme.Margin = new Padding(14, 6, 2, 0);
        return new[] { rowScan, rowFeatures, rowChoices, rowMenus };
    }

    /// <summary>Collapsible settings drawer on the right and its fold handle.</summary>
    private void BuildSettingsDrawer()
    {
        foldLbl = new Label
        {
            Location = new Point(474, 8),
            Size = new Size(18, 508),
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
    }

    /// <summary>Notification-area icon and its menu.</summary>
    private void BuildTrayIcon()
    {
        // Tray icon
        var contextMenu = new ContextMenuStrip();
        var powerOffTrayItem = new ToolStripMenuItem(Loc.T("poweroff_all"));
        powerOffTrayItem.Click += (_, _) => PowerOffAllWithConfirmation();
        var exitItem = new ToolStripMenuItem(Loc.T("exit"));
        exitItem.Click += (_, _) =>
        {
            if (!ConfirmExitFromTray()) return;
            _exitConfirmed = true;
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
    }
}
