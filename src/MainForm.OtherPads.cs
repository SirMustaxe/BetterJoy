using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>"Other controllers" line: PlayStation pads read by BetterJoy and Xbox pads monitored through XInput.</summary>
public partial class MainForm
{
    private Label _lblOtherPads;

    private Label BuildOtherPadsLabel()
    {
        _lblOtherPads = new Label
        {
            Location = new Point(12, 494),
            Size = new Size(456, 18),
            Font = new Font("Segoe UI", 8.2f),
            AutoEllipsis = true,
            Cursor = Cursors.Hand
        };
        ContextMenuStrip menu = BuildOtherPadsMenu();
        _lblOtherPads.Click += (_, _) => menu.Show(_lblOtherPads, new Point(0, _lblOtherPads.Height));
        btnTip.SetToolTip(_lblOtherPads, Loc.Pick("Clique para as opções de comandos PlayStation e Xbox.",
            "Click for PlayStation and Xbox controller options."));
        RefreshOtherPads(System.Array.Empty<XboxPadStatus>());
        return _lblOtherPads;
    }

    private ContextMenuStrip BuildOtherPadsMenu()
    {
        var menu = new ContextMenuStrip();
        (string Key, string Label, bool Default)[] options =
        {
            (SonyPadManager.EnabledKey, Loc.Pick("Ler comandos PlayStation (DualSense / DS4): giroscópio para emuladores, bateria, perfis",
                "Read PlayStation controllers (DualSense / DS4): gyro for emulators, battery, profiles"), true),
            (SonyPadManager.VirtualXboxKey, Loc.Pick("Criar comando Xbox virtual para PlayStation, com vibração (jogos sem suporte PS; use HidHide)",
                "Create a virtual Xbox pad for PlayStation, with rumble (games without PS support; use HidHide)"), false),
            (XboxMonitor.EnabledKey, Loc.Pick("Avisos de bateria dos comandos Xbox", "Battery alerts for Xbox controllers"), true),
        };
        foreach (var (key, label, def) in options)
        {
            var item = new ToolStripMenuItem(label) { CheckOnClick = true, Checked = AppSettings.GetBool(key, def) };
            item.CheckedChanged += (_, _) =>
            {
                AppSettings.SetAndSave(key, item.Checked.ToString().ToLowerInvariant());
                if (key == SonyPadManager.VirtualXboxKey)
                {
                    AppendTextBox(Loc.Pick("Aplica-se aos comandos PlayStation ligados a partir de agora.\r\n",
                        "Applies to PlayStation controllers connected from now on.\r\n"));
                }
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    /// <summary>Called every 10 s from the status timer.</summary>
    private void SampleOtherPads()
    {
        Program.sony?.SampleBatteries();
        if (Program.sony != null)
        {
            foreach (SonyController pad in Program.sony.Pads) UpdateSonyCard(pad);
        }
        RefreshOtherPads(XboxMonitor.SampleBatteries());
    }

    /// <summary>Puts a PlayStation controller in the first free slot (picture, battery badge, Locate).</summary>
    public void AssignSonySlot(SonyController pad)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new System.Action(() => AssignSonySlot(pad)));
            return;
        }
        for (int i = 0; i < con.Count; i++)
        {
            Button b = con[i];
            if (b.Enabled) continue;
            b.Tag = pad;
            b.Enabled = true;
            _infoButtons[i].Enabled = false; // controller info / power off are Nintendo-specific
            _offButtons[i].Enabled = false;
            loc[i].Tag = b;
            b.BackgroundImage = ControllerSlotArt.For(pad);
            UpdateSonyCard(pad);
            break;
        }
        RefreshOtherPads(System.Array.Empty<XboxPadStatus>());
    }

    public void ClearSonySlot(SonyController pad)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new System.Action(() => ClearSonySlot(pad)));
            return;
        }
        for (int i = 0; i < con.Count; i++)
        {
            Button b = con[i];
            if (b.Tag != pad) continue;
            b.Tag = null;
            b.Enabled = false;
            b.BackColor = Color.White;
            b.BackgroundImage = Properties.Resources.cross;
            statusBadges[i].Text = "--";
            statusBadges[i].ForeColor = Color.FromArgb(110, 120, 135);
            statusBadges[i].BackColor = Color.FromArgb(236, 240, 245);
            btnTip.SetToolTip(b, Loc.T("con_tooltip"));
            break;
        }
    }

    private void UpdateSonyCard(SonyController pad)
    {
        for (int i = 0; i < con.Count; i++)
        {
            Button b = con[i];
            if (b.Tag != pad) continue;
            int percent = pad.BatteryPercent;
            b.BackColor = percent switch
            {
                < 0 => Color.White,
                <= 10 => Color.FromArgb(255, 214, 214),
                <= 25 => Color.FromArgb(255, 232, 198),
                <= 50 => Color.FromArgb(248, 246, 206),
                _ => Color.FromArgb(214, 245, 222)
            };
            string transport = pad.IsBluetooth ? "BT" : "USB";
            string battery = percent < 0 ? "..." : $"{(pad.Charging ? "⚡" : "")}{percent}%";
            statusBadges[i].Text = $"{transport} • {battery}";
            statusBadges[i].ForeColor = Color.White;
            statusBadges[i].BackColor = pad.IsBluetooth ? Color.FromArgb(0, 110, 210) : Color.FromArgb(34, 139, 74);
            string gyro = pad.HasCalibration ? Loc.Pick("giroscópio calibrado", "gyro calibrated") : Loc.Pick("giroscópio: escala de fábrica", "gyro: factory scale");
            btnTip.SetToolTip(b, $"{pad.DisplayName}\r\n{transport} • {battery}\r\n{gyro}\r\nDSU: {pad.PadId + 1}");
            break;
        }
    }

    private void RefreshOtherPads(IReadOnlyList<XboxPadStatus> xbox)
    {
        if (_lblOtherPads == null) return;
        // PlayStation controllers have their own slot above; this line lists the Xbox pads BetterJoy only monitors.
        // Wired entries are skipped: BetterJoy's own virtual Xbox pads show up in XInput as wired controllers
        // (indistinguishable from a real wired pad), and a wired pad has no battery to watch anyway.
        var parts = new List<string>();
        foreach (XboxPadStatus x in xbox)
        {
            if (x.Wireless) parts.Add($"{x.DisplayName} ({x.BatteryText})");
        }

        _lblOtherPads.Text = Loc.Pick("Comandos Xbox sem fio: ", "Wireless Xbox controllers: ") +
            (parts.Count == 0 ? Loc.Pick("nenhum  ·  opções PlayStation/Xbox ▾", "none  ·  PlayStation/Xbox options ▾") : string.Join(" · ", parts));
    }
}
