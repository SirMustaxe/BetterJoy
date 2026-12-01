using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using BetterJoyForCemu;

namespace BetterJoy.Tests;

/// <summary>
/// Layout check helper: renders dialogs that need no connected controller to PNG files, so overlapping or clipped
/// controls can be reviewed without clicking through the app. Run: BetterJoy.Tests.exe --snapshots &lt;folder&gt;.
/// </summary>
internal static class FormSnapshots
{
    public static int Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Loc.Init(new CultureInfo("pt-PT"));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Save(new ProfileEditorForm(new ControllerProfile { Id = "demo", Name = "Nintendo Switch (Original A/B/X/Y)" }), outDir, "profile_editor.png");
        Save(new ProfileEditorForm(null), outDir, "profile_editor_new.png");
        Save(new BluetoothForm(), outDir, "bluetooth.png");
        Save(new CalibrateForm(), outDir, "calibrate.png");
        SaveSlotSheet(outDir);
        return 0;
    }

    /// <summary>Every slot picture side by side, on the slot's real size and colours (incl. real SPI colours).</summary>
    private static void SaveSlotSheet(string dir)
    {
        (SlotArtKind Kind, Color Body, Color Buttons)[] samples =
        {
            (SlotArtKind.ProController, Color.Empty, Color.Empty),
            (SlotArtKind.ProController, Color.FromArgb(0x32, 0x32, 0x32), Color.FromArgb(0xFF, 0xFF, 0xFF)), // standard Pro
            (SlotArtKind.JoyConLeft, Color.FromArgb(0x0A, 0xB9, 0xE6), Color.FromArgb(0x00, 0x1E, 0x1E)),    // neon blue
            (SlotArtKind.JoyConRight, Color.FromArgb(0xFF, 0x3C, 0x28), Color.FromArgb(0x1E, 0x0A, 0x0A)),   // neon red
            (SlotArtKind.JoyConPairLeft, Color.FromArgb(0x0A, 0xB9, 0xE6), Color.FromArgb(0x00, 0x1E, 0x1E)),
            (SlotArtKind.Snes, Color.Empty, Color.Empty),
            (SlotArtKind.DualSense, Color.Empty, Color.Empty),
            (SlotArtKind.DualShock4, Color.Empty, Color.Empty),
        };
        const int slotW = 204, slotH = 124, pad = 8; // native resolution of the slot pictures
        using var sheet = new Bitmap(pad + samples.Length * (slotW + pad), slotH + 2 * pad);
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(214, 245, 222)); // "connected" slot colour
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < samples.Length; i++)
            {
                Bitmap art = ControllerSlotArt.Render(samples[i].Kind, samples[i].Body, samples[i].Buttons);
                var dest = new Rectangle(pad + i * (slotW + pad), pad, slotW, slotH);
                g.DrawImage(art, dest);
                g.DrawRectangle(Pens.Silver, dest);
            }
        }
        sheet.Save(Path.Combine(dir, "slot_sheet.png"), ImageFormat.Png);
        Console.WriteLine($"slot_sheet.png: {samples.Length} slots");
    }

    /// <summary>Lists visible controls that stick out of their parent's client area (clipped on screen).</summary>
    private static void DumpOutOfBounds(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (!c.Visible) continue;
            Rectangle area = parent.ClientRectangle;
            if (c.Right > area.Right + 1 || c.Bottom > area.Bottom + 1 || c.Left < -1 || c.Top < -1)
            {
                Console.WriteLine($"  OUT  {c.GetType().Name} '{Short(c.Text)}' {c.Bounds} in {parent.GetType().Name} {area}");
            }
            DumpOutOfBounds(c);
        }
    }

    private static string Short(string s) => s == null ? "" : (s.Length > 30 ? s.Substring(0, 30) + "…" : s);

    private static void Save(Form form, string dir, string name)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
        bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
        Console.WriteLine($"{name}: {form.Width}x{form.Height} (client {form.ClientSize.Width}x{form.ClientSize.Height}, dpi {form.DeviceDpi})");
        DumpOutOfBounds(form);
        form.Close();
        form.Dispose();
    }
}
