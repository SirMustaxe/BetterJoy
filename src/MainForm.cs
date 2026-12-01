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

public partial class MainForm : Form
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

    private Label _lblBtStatus;
    private Label _lblVigemStatus;
    private Label _lblUdpStatus;
    private Label _lblHidHideStatus;

    private ComboBox _cmbProfiles;
    private CheckBox _autoProfilesBox;
    private CheckBox _autoHideBox;
    private CheckBox _startWithWindowsBox;
    private AutoProfileService _autoProfiles;
    private System.Windows.Forms.Timer _statusTimer;
    private const int StatusRefreshMs = 10000;
    private readonly HashSet<string> _knownConflicts = new(StringComparer.OrdinalIgnoreCase);
    private SyncModeWatcher _syncWatcher;
    private BluetoothDeviceEntry _pendingSync;
    private Label _lblProfileDesc;
    private ComboBox _cmbInactivity;

    private CheckBox passiveScanBox;
    private CheckBox startInTrayBox;
    private Button btn_bluetooth;
    private Button btn_reassign_open;
    private Button btn_open3rdP;
    private Button AutoCalibrate;
    private Button btn_hidhide;
    private Button btn_powerOffAll;
    private Button btn_clearLog;

    private Panel rightPanel;
    private TableLayoutPanel settingsTable;
    private Label foldLbl;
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

        Panel statusBar = BuildStatusBar();
        Panel profileBox = BuildProfileBar();
        GroupBox conCntrls = BuildControllerSlots();
        BuildSlotContextMenu();
        BuildActionButtons();
        FlowLayoutPanel[] optionRows = BuildLogAndOptions();
        BuildSettingsDrawer();
        BuildTrayIcon();

        // Add order is z-order (first = front), kept as before: option rows above the Clear button.
        Controls.AddRange(new Control[]
        {
            statusBar, profileBox, conCntrls, btn_bluetooth, AutoCalibrate, btn_reassign_open,
            btn_open3rdP, btn_hidhide, btn_powerOffAll, console
        });
        Controls.AddRange(optionRows);
        Controls.AddRange(new Control[] { btn_clearLog, foldLbl, rightPanel, BuildOtherPadsLabel() });

        Padding = new Padding(0, 0, 8, 8);
        Load += MainForm_Load;
        Resize += MainForm_Resize;
        FormClosing += MainForm_FormClosing;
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
            btnTip.SetToolTip(_lblHidHideStatus, Loc.Pick("Clique para ver como resolver: ", "Click to see how to fix: ") +
                string.Join(", ", conflicts.Select(c => c.DisplayName)));
        }
        else
        {
            bool hidHide = HidHideHelper.IsInstalled();
            _lblHidHideStatus.Text = hidHide ? "HidHide: OK" : "HidHide: --";
            _lblHidHideStatus.ForeColor = hidHide ? Color.FromArgb(25, 125, 55) : Color.FromArgb(110, 115, 125);
            btnTip.SetToolTip(_lblHidHideStatus, Loc.Pick("Clique para diagnóstico de conflitos e drivers.", "Click for conflict and driver diagnostics."));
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
            SampleOtherPads();
        };
        _statusTimer.Start();
        IReadOnlyList<InputConflict> startupConflicts = ConflictDetector.FindRunningConflicts();
        if (startupConflicts.Count > 0)
        {
            AppendTextBox(Loc.Pick("Aviso: apps que podem causar input duplicado: ", "Warning: apps that may cause double input: ") +
                          string.Join(", ", startupConflicts.Select(c => c.DisplayName)) +
                          Loc.Pick(" (clique no aviso na barra de estado).\r\n", " (click the warning in the status bar).\r\n"));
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
            AppendTextBox(Loc.Pick("Erro ao gravar as definições.\r\n", "Error writing app settings.\r\n"));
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

    /// <summary>
    /// One row of options under the log. Controls keep their own size; labels and check boxes get a top margin
    /// so their text lines up with the combo boxes and buttons in the same row.
    /// </summary>
    private static FlowLayoutPanel MakeOptionRow(int y, params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            Location = new Point(9, y),
            Size = new Size(462, 26),
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Color.Transparent
        };
        foreach (Control c in controls)
        {
            c.Margin = c switch
            {
                Label => new Padding(3, 6, 2, 0),
                CheckBox => new Padding(3, 4, 10, 0),
                _ => new Padding(3, 1, 3, 0)
            };
            row.Controls.Add(c);
        }
        return row;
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
            AppendTextBox(Loc.Pick("Erro ao gravar as definições.\r\n", "Error writing app settings.\r\n"));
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
