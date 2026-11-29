using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BetterJoyForCemu;

public class _3rdPartyControllers : Form
{
    public class SController
    {
        public string name;
        public ushort product_id;
        public ushort vendor_id;
        public string serial_number;
        public byte type;
        public bool matchAnySerial;

        public SController(string name, ushort vendor_id, ushort product_id, byte type, string serial_number, bool matchAnySerial = false)
        {
            this.name = name;
            this.vendor_id = vendor_id;
            this.product_id = product_id;
            this.type = type;
            this.serial_number = serial_number ?? string.Empty;
            this.matchAnySerial = matchAnySerial;
        }

        public override bool Equals(object obj)
        {
            if (obj is not SController other) return false;
            return other.product_id == product_id && other.vendor_id == vendor_id &&
                   string.Equals(other.serial_number, serial_number, StringComparison.OrdinalIgnoreCase);
        }

        public override int GetHashCode() => HashCode.Combine(product_id, vendor_id, serial_number);

        public override string ToString()
        {
            string tag = matchAnySerial ? " [USB+BT]" : "";
            return (name ?? Loc.Pick($"Dispositivo não identificado ({vendor_id:X4}:{product_id:X4})", $"Unidentified Device ({vendor_id:X4}:{product_id:X4})")) + tag;
        }

        public string Serialise()
        {
            return matchAnySerial
                ? $"{name}|{vendor_id}|{product_id}|{type}|{serial_number}|1"
                : $"{name}|{vendor_id}|{product_id}|{type}|{serial_number}";
        }
    }

    private static readonly string _filePath = Path.Combine(AppContext.BaseDirectory, "3rdPartyControllers");

    private readonly ListBox list_allControllers;
    private readonly ListBox list_customControllers;
    private readonly Button btn_add;
    private readonly Button btn_remove;
    private readonly Button btn_refresh;
    private readonly Button btn_apply;
    private readonly Button btn_applyAndClose;
    private readonly GroupBox group_props;
    private readonly ComboBox chooseType;
    private readonly CheckBox chk_matchAnySerial;
    private readonly CheckBox chk_showAllHid;
    private readonly ToolTip tip_device;

    public _3rdPartyControllers()
    {
        Text = Loc.T("add3_title");
        ClientSize = new Size(650, 415);
        MinimumSize = new Size(580, 380);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        Icon = Properties.Resources.betterjoyforcemu_icon;

        tip_device = new ToolTip();

        var lblAll = new Label { Text = Loc.T("add3_all"), AutoSize = true, Location = new Point(12, 10) };
        var lblSaved = new Label { Text = Loc.T("add3_saved"), AutoSize = true, Location = new Point(358, 10) };

        list_allControllers = new ListBox
        {
            Location = new Point(12, 32),
            Size = new Size(270, 325),
            HorizontalScrollbar = true
        };
        list_allControllers.SelectedValueChanged += (_, _) =>
        {
            if (list_allControllers.SelectedItem is SController c)
            {
                tip_device.Show(c.ToString(), list_allControllers);
            }
        };

        btn_add = new Button { Text = "->", Location = new Point(290, 45), Size = new Size(60, 28), UseVisualStyleBackColor = true };
        btn_add.Click += (_, _) =>
        {
            if (list_allControllers.SelectedItem is SController c)
            {
                if (c.type == 0) c.type = 1; // default Pro Controller
                list_customControllers.Items.Add(c);
                list_allControllers.Items.Remove(c);
                list_customControllers.SelectedItem = c;
            }
        };

        btn_refresh = new Button { Text = Loc.T("add3_refresh"), Location = new Point(290, 82), Size = new Size(60, 42), UseVisualStyleBackColor = true };
        btn_refresh.Click += (_, _) => RefreshControllerList();

        btn_remove = new Button { Text = "<-", Location = new Point(290, 132), Size = new Size(60, 28), UseVisualStyleBackColor = true };
        btn_remove.Click += (_, _) =>
        {
            if (list_customControllers.SelectedItem is SController c)
            {
                list_allControllers.Items.Add(c);
                list_customControllers.Items.Remove(c);
            }
        };

        list_customControllers = new ListBox
        {
            Location = new Point(358, 32),
            Size = new Size(278, 175),
            HorizontalScrollbar = true
        };
        list_customControllers.SelectedValueChanged += (_, _) => UpdatePropsPanel();

        group_props = new GroupBox
        {
            Text = Loc.T("config_title"),
            Location = new Point(358, 214),
            Size = new Size(278, 110),
            Enabled = false
        };

        var lblType = new Label { Text = Loc.T("add3_type"), AutoSize = true, Location = new Point(12, 26) };
        chooseType = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(72, 22),
            Size = new Size(192, 24)
        };
        chooseType.Items.AddRange(new object[] { "Pro Controller", "Left Joycon", "Right Joycon" });
        chooseType.SelectedIndexChanged += (_, _) =>
        {
            if (list_customControllers.SelectedItem is SController c && chooseType.SelectedIndex >= 0)
            {
                c.type = (byte)(chooseType.SelectedIndex + 1);
            }
        };

        chk_matchAnySerial = new CheckBox
        {
            Text = Loc.T("add3_match_any"),
            Location = new Point(12, 56),
            Size = new Size(256, 42)
        };
        chk_matchAnySerial.CheckedChanged += (_, _) =>
        {
            if (list_customControllers.SelectedItem is SController c)
            {
                c.matchAnySerial = chk_matchAnySerial.Checked;
                int idx = list_customControllers.SelectedIndex;
                if (idx >= 0) list_customControllers.Items[idx] = c;
            }
        };

        group_props.Controls.AddRange(new Control[] { lblType, chooseType, chk_matchAnySerial });

        chk_showAllHid = new CheckBox
        {
            Text = Loc.T("add3_show_all_hid"),
            AutoSize = true,
            Location = new Point(12, 368)
        };
        chk_showAllHid.CheckedChanged += (_, _) => RefreshControllerList();

        btn_apply = new Button { Text = Loc.T("apply"), Location = new Point(450, 366), Size = new Size(90, 30), UseVisualStyleBackColor = true };
        btn_apply.Click += (_, _) => SaveToFile();

        btn_applyAndClose = new Button { Text = Loc.T("close"), Location = new Point(546, 366), Size = new Size(90, 30), UseVisualStyleBackColor = true };
        btn_applyAndClose.Click += (_, _) => { SaveToFile(); Close(); };

        Controls.AddRange(new Control[]
        {
            lblAll, lblSaved, list_allControllers, btn_add, btn_refresh, btn_remove,
            list_customControllers, group_props, chk_showAllHid, btn_apply, btn_applyAndClose
        });

        FormClosing += (_, _) => SaveToFile();

        LoadFromFile();
        CopyCustomControllers();
        RefreshControllerList();
    }

    private void UpdatePropsPanel()
    {
        if (list_customControllers.SelectedItem is SController c)
        {
            tip_device.Show(c.ToString(), list_customControllers);
            chooseType.SelectedIndex = Math.Clamp(c.type - 1, 0, 2);
            chk_matchAnySerial.Checked = c.matchAnySerial;
            group_props.Enabled = true;
        }
        else
        {
            chooseType.SelectedIndex = -1;
            chk_matchAnySerial.Checked = false;
            group_props.Enabled = false;
        }
    }

    private void LoadFromFile()
    {
        if (!File.Exists(_filePath)) return;
        foreach (string rawLine in File.ReadAllLines(_filePath))
        {
            string line = rawLine?.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            string[] parts = line.Split('|');
            if (parts.Length < 4) continue;

            if (!ushort.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort vid)) continue;
            if (!ushort.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort pid)) continue;
            if (!byte.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte type)) continue;
            string serial = parts.Length > 4 ? parts[4] : string.Empty;
            bool matchAny = (parts.Length > 5 && (parts[5] == "1" || parts[5].Equals("true", StringComparison.OrdinalIgnoreCase))) || serial == "*";

            list_customControllers.Items.Add(new SController(parts[0], vid, pid, type, serial, matchAny));
        }
    }

    public void CopyCustomControllers()
    {
        Program.thirdPartyCons.Clear();
        foreach (SController item in list_customControllers.Items)
        {
            Program.thirdPartyCons.Add(item);
        }
    }

    private void SaveToFile()
    {
        var lines = new List<string>();
        foreach (SController item in list_customControllers.Items)
        {
            lines.Add(item.Serialise());
        }
        File.WriteAllLines(_filePath, lines);
        CopyCustomControllers();
    }

    private bool ContainsController(ListBox lb, ushort vid, ushort pid, string serial)
    {
        foreach (SController item in lb.Items)
        {
            if (item != null && item.vendor_id == vid && item.product_id == pid &&
                string.Equals(item.serial_number, serial, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private void RefreshControllerList()
    {
        list_allControllers.Items.Clear();
        HIDapi.EnsureLoaded();
        IntPtr root = HIDapi.hid_enumerate(0, 0);
        IntPtr cur = root;
        bool showAll = chk_showAllHid.Checked;

        try
        {
            while (cur != IntPtr.Zero)
            {
                var info = Marshal.PtrToStructure<HIDapi.hid_device_info>(cur);
                bool isGamepad = info.usage_page == 0 || (info.usage_page == 0x01 && (info.usage == 0x05 || info.usage == 0x04));
                if (!showAll && !isGamepad && info.vendor_id != 0x057E)
                {
                    cur = info.next;
                    continue;
                }

                string serial = HIDapi.ExtractMacOrSerial(info.serial_number, info.path);
                if (string.IsNullOrEmpty(serial))
                {
                    serial = $"path_{info.vendor_id:X4}_{info.product_id:X4}";
                }

                string transport = HIDapi.IsBluetoothPath(info.path) ? "BT" : "USB";
                string prodName = string.IsNullOrWhiteSpace(info.product_string) ? "HID Device" : info.product_string.Trim();
                string label = $"[{transport}] {prodName} ({info.vendor_id:X4}:{info.product_id:X4} - {serial})";

                if (!ContainsController(list_customControllers, info.vendor_id, info.product_id, serial) &&
                    !ContainsController(list_allControllers, info.vendor_id, info.product_id, serial))
                {
                    list_allControllers.Items.Add(new SController(label, info.vendor_id, info.product_id, 1, serial));
                }

                cur = info.next;
            }
        }
        finally
        {
            if (root != IntPtr.Zero) HIDapi.hid_free_enumeration(root);
        }
    }
}
