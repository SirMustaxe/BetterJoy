using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BetterJoyForCemu;

public class BluetoothForm : Form
{
    private readonly Label _lblRadioStatus;
    private readonly Label _lblHint;
    private readonly ListView _listDevices;
    private readonly CheckBox _chkShowAll;
    private readonly Button _btnScan;
    private readonly Button _btnRefresh;
    private readonly Button _btnPairConnect;
    private readonly Button _btnReconnectHid;
    private readonly Button _btnRepair;
    private readonly Button _btnUnpair;
    private readonly Button _btnWinBt;
    private readonly Button _btnClose;
    private readonly Label _lblActionStatus;

    private List<BluetoothDeviceEntry> _cachedDevices = new();
    private bool _busy;

    public BluetoothForm()
    {
        // This window runs its own scans; the background Sync watcher stays quiet meanwhile.
        SyncModeWatcher.PauseScanning = true;
        FormClosed += (_, _) => SyncModeWatcher.PauseScanning = false;
        Text = Loc.T("bt_mgr_title");
        ClientSize = new Size(760, 480);
        MinimumSize = new Size(660, 420);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9f);
        Icon = Properties.Resources.betterjoyforcemu_icon;

        var topPanel = new Panel { Dock = DockStyle.Top, Height = 82, Padding = new Padding(12, 10, 12, 6), BackColor = Color.FromArgb(245, 248, 252) };
        _lblRadioStatus = new Label
        {
            AutoSize = false,
            Location = new Point(12, 10),
            Size = new Size(540, 22),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(25, 55, 95)
        };
        _btnWinBt = new Button
        {
            Text = Loc.T("bt_win_settings"),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(575, 8),
            Size = new Size(172, 26),
            UseVisualStyleBackColor = true
        };
        _btnWinBt.Click += (_, _) => BluetoothManager.OpenWindowsBluetoothSettings();

        _lblHint = new Label
        {
            AutoSize = false,
            Location = new Point(12, 36),
            Size = new Size(734, 40),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = Loc.T("bt_instructions"),
            ForeColor = Color.FromArgb(65, 75, 90)
        };
        topPanel.Controls.Add(_lblRadioStatus);
        topPanel.Controls.Add(_btnWinBt);
        topPanel.Controls.Add(_lblHint);

        _listDevices = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            MultiSelect = false,
            HideSelection = false
        };
        _listDevices.Columns.Add(Loc.T("bt_col_name"), 250);
        _listDevices.Columns.Add(Loc.T("bt_col_mac"), 165);
        _listDevices.Columns.Add(Loc.T("bt_col_state"), 145);
        _listDevices.Columns.Add(Loc.T("bt_col_type"), 140);
        _listDevices.SelectedIndexChanged += (_, _) => UpdateButtons();
        _listDevices.DoubleClick += async (_, _) => await PairSelectedAsync();

        var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 112, Padding = new Padding(12, 8, 12, 10) };

        _chkShowAll = new CheckBox
        {
            Text = Loc.T("bt_show_all"),
            AutoSize = true,
            Location = new Point(12, 6)
        };
        _chkShowAll.CheckedChanged += (_, _) => PopulateList();

        _lblActionStatus = new Label
        {
            AutoSize = false,
            Location = new Point(280, 7),
            Size = new Size(468, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.FromArgb(50, 70, 95)
        };

        _btnScan = new Button { Text = Loc.T("bt_scan"), Location = new Point(12, 34), Size = new Size(155, 30), BackColor = Color.FromArgb(0, 110, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        _btnScan.FlatAppearance.BorderSize = 0;
        _btnScan.Click += async (_, _) => await RefreshDevicesAsync(issueInquiry: true);

        _btnRefresh = new Button { Text = Loc.T("bt_refresh"), Location = new Point(172, 34), Size = new Size(96, 30), UseVisualStyleBackColor = true };
        _btnRefresh.Click += async (_, _) => await RefreshDevicesAsync(issueInquiry: false);

        _btnPairConnect = new Button { Text = Loc.T("bt_pair_connect"), Location = new Point(273, 34), Size = new Size(124, 30), UseVisualStyleBackColor = true };
        _btnPairConnect.Click += async (_, _) => await PairSelectedAsync();

        _btnReconnectHid = new Button { Text = Loc.T("bt_reconnect_hid"), Location = new Point(402, 34), Size = new Size(110, 30), UseVisualStyleBackColor = true };
        _btnReconnectHid.Click += async (_, _) => await ReconnectSelectedAsync();

        _btnRepair = new Button { Text = Loc.T("bt_repair"), Location = new Point(517, 34), Size = new Size(112, 30), UseVisualStyleBackColor = true };
        _btnRepair.Click += async (_, _) => await RepairSelectedAsync();

        _btnUnpair = new Button { Text = Loc.T("bt_unpair"), Location = new Point(634, 34), Size = new Size(114, 30), UseVisualStyleBackColor = true };
        _btnUnpair.Click += async (_, _) => await UnpairSelectedAsync();

        _btnClose = new Button
        {
            Text = Loc.T("close"),
            Location = new Point(658, 72),
            Size = new Size(90, 28),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            UseVisualStyleBackColor = true
        };
        _btnClose.Click += (_, _) => Close();

        bottomPanel.Controls.AddRange(new Control[]
        {
            _chkShowAll, _lblActionStatus, _btnScan, _btnRefresh,
            _btnPairConnect, _btnReconnectHid, _btnRepair, _btnUnpair, _btnClose
        });

        var listContainer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 4) };
        listContainer.Controls.Add(_listDevices);

        Controls.Add(listContainer);
        Controls.Add(bottomPanel);
        Controls.Add(topPanel);

        Load += async (_, _) =>
        {
            UpdateRadioBanner();
            await RefreshDevicesAsync(issueInquiry: false);
        };
    }

    private void UpdateRadioBanner()
    {
        BluetoothRadioStatus radio = BluetoothManager.GetLocalRadioInfo();
        if (radio.Available)
        {
            _lblRadioStatus.Text = $"{Loc.T("bt_adapter_lbl")} {radio.Name} ({radio.FormattedMac})";
            _lblRadioStatus.ForeColor = Color.FromArgb(20, 100, 50);
        }
        else
        {
            _lblRadioStatus.Text = $"{Loc.T("bt_adapter_lbl")} {Loc.T("bt_status_off")}";
            _lblRadioStatus.ForeColor = Color.FromArgb(165, 45, 45);
        }
    }

    private void SetBusy(bool busy, string status = "")
    {
        _busy = busy;
        _lblActionStatus.Text = status;
        _btnScan.Enabled = !busy;
        _btnRefresh.Enabled = !busy;
        UpdateButtons();
    }

    private BluetoothDeviceEntry SelectedDevice =>
        _listDevices.SelectedItems.Count > 0 ? _listDevices.SelectedItems[0].Tag as BluetoothDeviceEntry : null;

    private void UpdateButtons()
    {
        BluetoothDeviceEntry sel = SelectedDevice;
        bool hasSel = !_busy && sel != null;
        _btnPairConnect.Enabled = hasSel;
        _btnReconnectHid.Enabled = hasSel && (sel.Remembered || sel.Authenticated);
        _btnRepair.Enabled = hasSel && (sel.Remembered || sel.Authenticated);
        _btnUnpair.Enabled = hasSel && (sel.Remembered || sel.Authenticated);
    }

    private async Task RefreshDevicesAsync(bool issueInquiry, string overrideStatus = null)
    {
        if (_busy) return;
        SetBusy(true, issueInquiry ? Loc.T("bt_scanning") : "...");
        try
        {
            _cachedDevices = await Task.Run(() => BluetoothManager.GetBluetoothDevices(issueInquiry, 4));
            PopulateList();
            UpdateRadioBanner();
            SetBusy(false, overrideStatus ?? $"{_listDevices.Items.Count} device(s)");
        }
        catch (Exception ex)
        {
            SetBusy(false, ex.Message);
        }
    }

    private void PopulateList()
    {
        _listDevices.BeginUpdate();
        _listDevices.Items.Clear();

        bool showAll = _chkShowAll.Checked;
        foreach (BluetoothDeviceEntry dev in _cachedDevices)
        {
            if (!showAll && !dev.IsController) continue;

            string stateText = dev.Connected
                ? Loc.T("bt_state_connected")
                : (dev.Remembered || dev.Authenticated ? Loc.T("bt_state_paired") : Loc.T("bt_state_discovered"));
            string typeText = (dev.IsController ? Loc.T("bt_type_controller") : Loc.T("bt_type_other")) + (dev.IsBle ? " (BLE)" : "");

            var item = new ListViewItem(new[] { dev.Name, dev.FormattedMac, stateText, typeText })
            {
                Tag = dev
            };
            if (dev.Connected) item.BackColor = Color.FromArgb(228, 248, 232);
            else if (dev.Remembered || dev.Authenticated) item.BackColor = Color.FromArgb(234, 243, 255);

            _listDevices.Items.Add(item);
        }

        _listDevices.EndUpdate();
        if (_listDevices.Items.Count > 0 && _listDevices.SelectedItems.Count == 0)
        {
            _listDevices.Items[0].Selected = true;
            _listDevices.Items[0].Focused = true;
        }
        UpdateButtons();
    }

    private async Task PairSelectedAsync()
    {
        BluetoothDeviceEntry sel = SelectedDevice;
        if (sel == null || _busy) return;

        IntPtr hwnd = Handle;
        SetBusy(true, $"A emparelhar {sel.Name}...");
        try
        {
            var (ok, msg) = await Task.Run(() => BluetoothManager.PairAndConnect(sel.Address, hwnd));
            Program.mgr?.form?.AppendTextBox($"[BT] {sel.Name} ({sel.FormattedMac}): {msg}\r\n");
            Notifications.PairingResult(sel.Name, ok, msg);
            if (ok)
            {
                await Task.Delay(500);
                await Task.Run(() => Program.mgr?.CheckForNewControllers());
            }
            else
            {
                MessageBox.Show(this, msg + "\r\n\r\nSe o comando estiver em modo Sync, tente também 'Definições BT do Windows'.", "Bluetooth", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            SetBusy(false, msg);
            await RefreshDevicesAsync(issueInquiry: false, overrideStatus: msg);
        }
        catch (Exception ex)
        {
            SetBusy(false, ex.Message);
            MessageBox.Show(this, ex.ToString(), "Erro Bluetooth", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ReconnectSelectedAsync()
    {
        BluetoothDeviceEntry sel = SelectedDevice;
        if (sel == null || _busy) return;

        SetBusy(true, $"A reconectar HID {sel.Name}...");
        try
        {
            var (ok, msg) = await Task.Run(() => BluetoothManager.ReconnectHidService(sel.Address));
            Program.mgr?.form?.AppendTextBox($"[BT] Reconnect {sel.Name}: {msg}\r\n");
            if (ok)
            {
                await Task.Delay(600);
                await Task.Run(() => Program.mgr?.CheckForNewControllers());
            }
            SetBusy(false, msg);
            await RefreshDevicesAsync(issueInquiry: false, overrideStatus: msg);
        }
        catch (Exception ex)
        {
            SetBusy(false, ex.Message);
            MessageBox.Show(this, ex.Message, "Erro Bluetooth", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RepairSelectedAsync()
    {
        BluetoothDeviceEntry sel = SelectedDevice;
        if (sel == null || _busy) return;

        // Guided repair: clearing the Windows pairing only helps if the controller is ready to pair again.
        DialogResult go = MessageBox.Show(this,
            $"Reparar ligação de \"{sel.Name}\":\r\n\r\n" +
            "1. Desligue o cabo USB do comando.\r\n" +
            "2. Mantenha premido o botão Sync (topo, junto à porta USB-C) até as luzes correrem.\r\n" +
            "3. Carregue em OK nos próximos segundos.\r\n\r\n" +
            "O emparelhamento antigo no Windows será apagado e feito de novo.",
            "Reparar Ligação (Limpar Cache + Reemparelhar)", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (go != DialogResult.OK) return;

        IntPtr hwnd = Handle;
        SetBusy(true, $"A reparar ligação {sel.Name}...");
        try
        {
            var (ok, msg) = await Task.Run(() => BluetoothManager.RepairDeviceConnection(sel.Address, hwnd));
            Program.mgr?.form?.AppendTextBox($"[BT] Repair {sel.Name}: {msg}\r\n");
            if (ok)
            {
                await Task.Delay(700);
                await Task.Run(() => Program.mgr?.CheckForNewControllers());
            }
            else
            {
                MessageBox.Show(this, msg + "\r\n\r\nSe continuar a falhar, use 'Definições BT do Windows' → Adicionar dispositivo.",
                    "Reparar Ligação", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            SetBusy(false, msg);
            await RefreshDevicesAsync(issueInquiry: false, overrideStatus: msg);
        }
        catch (Exception ex)
        {
            SetBusy(false, ex.Message);
            MessageBox.Show(this, ex.Message, "Erro Bluetooth", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task UnpairSelectedAsync()
    {
        BluetoothDeviceEntry sel = SelectedDevice;
        if (sel == null || _busy) return;

        SetBusy(true, $"A remover {sel.Name}...");
        try
        {
            var (_, msg) = await Task.Run(() => BluetoothManager.UnpairDevice(sel.Address));
            Program.mgr?.form?.AppendTextBox($"[BT] Unpair {sel.Name}: {msg}\r\n");
            SetBusy(false, msg);
            await RefreshDevicesAsync(issueInquiry: false, overrideStatus: msg);
        }
        catch (Exception ex)
        {
            SetBusy(false, ex.Message);
        }
    }
}
