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
        return 0;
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
