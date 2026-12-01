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
        RefreshOtherPads(XboxMonitor.SampleBatteries());
    }

    private void RefreshOtherPads(IReadOnlyList<XboxPadStatus> xbox)
    {
        if (_lblOtherPads == null) return;
        var parts = new List<string>();
        if (Program.sony != null)
        {
            foreach (SonyController p in Program.sony.Pads)
            {
                string battery = p.BatteryPercent < 0 ? "?" : $"{p.BatteryPercent}%{(p.Charging ? " ⚡" : "")}";
                parts.Add($"{p.DisplayName} {battery}");
            }
        }
        foreach (XboxPadStatus x in xbox) parts.Add($"{x.DisplayName} ({x.BatteryText})");

        _lblOtherPads.Text = Loc.Pick("Outros comandos: ", "Other controllers: ") +
            (parts.Count == 0 ? Loc.Pick("nenhum (DualSense, DS4, Xbox)", "none (DualSense, DS4, Xbox)") : string.Join(" · ", parts));
    }
}
