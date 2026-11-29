using System;
using System.Drawing;
using System.Windows.Forms;
using WindowsInput;
using WindowsInput.Events;
using WindowsInput.Events.Sources;

namespace BetterJoyForCemu;

public class Reassign : Form
{
    private IKeyboardEventSource keyboard;
    private IMouseEventSource mouse;
    private readonly ContextMenuStrip menu_joy_buttons = new();
    private Control curAssignment;

    private readonly SplitButton btn_capture = new();
    private readonly SplitButton btn_home = new();
    private readonly SplitButton btn_sl_l = new();
    private readonly SplitButton btn_sr_l = new();
    private readonly SplitButton btn_sl_r = new();
    private readonly SplitButton btn_sr_r = new();
    private readonly SplitButton btn_shake = new();
    private readonly SplitButton btn_reset_mouse = new();
    private readonly SplitButton btn_active_gyro = new();
    private readonly ToolTip tip_reassign = new();

    public Reassign()
    {
        Text = Loc.T("reassign_title");
        ClientSize = new Size(270, 360);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9f);
        Icon = Properties.Resources.betterjoyforcemu_icon;

        foreach (int val in Enum.GetValues(typeof(Joycon.Button)))
        {
            var mi = new ToolStripMenuItem(Enum.GetName(typeof(Joycon.Button), val)) { Tag = val };
            menu_joy_buttons.Items.Add(mi);
        }
        menu_joy_buttons.ItemClicked += Menu_joy_buttons_ItemClicked;

        var rows = new (string Label, string Key, SplitButton Btn)[]
        {
            ("Capture", "capture", btn_capture),
            ("Home", "home", btn_home),
            ("SL Left Joy-Con", "sl_l", btn_sl_l),
            ("SR Left Joy-Con", "sr_l", btn_sr_l),
            ("SL Right Joy-Con", "sl_r", btn_sl_r),
            ("SR Right Joy-Con", "sr_r", btn_sr_r),
            ("Shake Input", "shake", btn_shake),
            ("Re-Centre Gyro", "reset_mouse", btn_reset_mouse),
            ("Activate Gyro", "active_gyro", btn_active_gyro)
        };

        int y = 14;
        foreach (var (label, key, btn) in rows)
        {
            var lbl = new Label { Text = label, AutoSize = true, Location = new Point(14, y + 4) };
            btn.Location = new Point(132, y);
            btn.Size = new Size(122, 26);
            btn.Tag = key;
            btn.Menu = menu_joy_buttons;
            btn.TextAlign = ContentAlignment.MiddleLeft;
            btn.UseVisualStyleBackColor = true;
            btn.MouseDown += Remap;
            GetPrettyName(btn);
            tip_reassign.SetToolTip(btn, Loc.Pick("Clique esquerdo para detetar a tecla.\r\nClique do meio para repor.\r\nClique direito para botões do Joy-Con.", "Left-click to detect input.\r\nMiddle-click to reset default.\r\nRight-click for Joy-Con buttons."));

            Controls.Add(lbl);
            Controls.Add(btn);
            y += 32;
        }

        var btnClose = new Button { Text = Loc.T("okay"), Location = new Point(14, y + 8), Size = new Size(112, 28), UseVisualStyleBackColor = true };
        btnClose.Click += (_, _) => { Config.Save(); Close(); };

        var btnApply = new Button { Text = Loc.T("apply"), Location = new Point(142, y + 8), Size = new Size(112, 28), UseVisualStyleBackColor = true };
        btnApply.Click += (_, _) => Config.Save();

        Controls.Add(btnClose);
        Controls.Add(btnApply);

        Load += Reassign_Load;
        FormClosing += Reassign_FormClosing;
    }

    private void Menu_joy_buttons_ItemClicked(object sender, ToolStripItemClickedEventArgs e)
    {
        if (sender is Control menu && menu.Tag is SplitButton btn)
        {
            Config.SetValue((string)btn.Tag, "joy_" + e.ClickedItem.Tag);
            GetPrettyName(btn);
        }
    }

    private void Remap(object sender, MouseEventArgs e)
    {
        if (sender is not SplitButton btn) return;
        if (e.Button == MouseButtons.Left)
        {
            btn.Text = "...";
            curAssignment = btn;
        }
        else if (e.Button == MouseButtons.Middle)
        {
            string key = (string)btn.Tag;
            Config.SetValue(key, Config.GetDefaultValue(key));
            GetPrettyName(btn);
        }
    }

    private void Reassign_Load(object sender, EventArgs e)
    {
        try
        {
            keyboard = WindowsInput.Capture.Global.KeyboardAsync();
            keyboard.KeyEvent += Keyboard_KeyEvent;
            mouse = WindowsInput.Capture.Global.MouseAsync();
            mouse.MouseEvent += Mouse_MouseEvent;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Reassign", Loc.Pick("Captura de teclado/rato indisponível: não é possível gravar teclas para remapear", "Keyboard/mouse capture unavailable: cannot record keys for remapping"), ex);
        }
    }

    private void Mouse_MouseEvent(object sender, EventSourceEventArgs<MouseEvent> e)
    {
        if (curAssignment != null && e.Data.ButtonDown != null)
        {
            Config.SetValue((string)curAssignment.Tag, "mse_" + (int)e.Data.ButtonDown.Button);
            AsyncPrettyName(curAssignment);
            curAssignment = null;
            e.Next_Hook_Enabled = false;
        }
    }

    private void Keyboard_KeyEvent(object sender, EventSourceEventArgs<KeyboardEvent> e)
    {
        if (curAssignment != null && e.Data.KeyDown != null)
        {
            Config.SetValue((string)curAssignment.Tag, "key_" + (int)e.Data.KeyDown.Key);
            AsyncPrettyName(curAssignment);
            curAssignment = null;
            e.Next_Hook_Enabled = false;
        }
    }

    private void Reassign_FormClosing(object sender, FormClosingEventArgs e)
    {
        keyboard?.Dispose();
        mouse?.Dispose();
    }

    private void AsyncPrettyName(Control c)
    {
        if (InvokeRequired) BeginInvoke(new Action<Control>(AsyncPrettyName), c);
        else GetPrettyName(c);
    }

    private void GetPrettyName(Control c)
    {
        string text = Config.Value((string)c.Tag);
        if (string.IsNullOrEmpty(text) || text == "0")
        {
            c.Text = c == btn_home ? "Guide" : "";
            return;
        }

        if (int.TryParse(text.Substring(4), out int code))
        {
            Type enumType = text.StartsWith("joy_", StringComparison.Ordinal)
                ? typeof(Joycon.Button)
                : (text.StartsWith("key_", StringComparison.Ordinal) ? typeof(KeyCode) : typeof(ButtonCode));
            c.Text = Enum.GetName(enumType, code) ?? text;
        }
        else
        {
            c.Text = text;
        }
    }
}
