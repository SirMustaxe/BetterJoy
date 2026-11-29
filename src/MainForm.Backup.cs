using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>Settings backup: export/import everything as one .bjbackup file.</summary>
public partial class MainForm
{
    private ContextMenuStrip BuildBackupMenu()
    {
        var menu = new ContextMenuStrip();
        var export = new ToolStripMenuItem(Loc.Pick("Exportar definições…", "Export settings…"));
        export.Click += (_, _) => ExportSettings();
        var import = new ToolStripMenuItem(Loc.Pick("Importar definições…", "Import settings…"));
        import.Click += (_, _) => ImportSettings();
        menu.Items.AddRange(new ToolStripItem[] { export, import });
        return menu;
    }

    private void ExportSettings()
    {
        using var dlg = new SaveFileDialog
        {
            Title = Loc.Pick("Exportar definições do BetterJoy", "Export BetterJoy settings"),
            Filter = Loc.Pick($"Cópia de segurança BetterJoy (*{SettingsBackup.Extension})|*{SettingsBackup.Extension}", $"BetterJoy backup (*{SettingsBackup.Extension})|*{SettingsBackup.Extension}"),
            FileName = $"BetterJoy_{DateTime.Now:yyyy-MM-dd}{SettingsBackup.Extension}"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Config.Save(); // flush pending 'settings' changes first
        try
        {
            int files = SettingsBackup.Export(dlg.FileName);
            AppendTextBox(Loc.Pick($"Definições exportadas ({files} ficheiros): {dlg.FileName}\r\n", $"Settings exported ({files} files): {dlg.FileName}\r\n"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, Loc.Pick("Exportar definições", "Export settings"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ImportSettings()
    {
        using var dlg = new OpenFileDialog
        {
            Title = Loc.Pick("Importar definições do BetterJoy", "Import BetterJoy settings"),
            Filter = Loc.Pick($"Cópia de segurança BetterJoy (*{SettingsBackup.Extension})|*{SettingsBackup.Extension}", $"BetterJoy backup (*{SettingsBackup.Extension})|*{SettingsBackup.Extension}")
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        DialogResult answer = MessageBox.Show(this,
            Loc.Pick("As definições atuais vão ser substituídas (é guardada uma cópia antes) e o BetterJoy vai reiniciar.\r\n\r\nContinuar?", "Current settings will be replaced (a copy is saved first) and BetterJoy will restart.\r\n\r\nContinue?"),
            Loc.Pick("Importar definições", "Import settings"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        try
        {
            var (safety, restored) = SettingsBackup.Import(dlg.FileName);
            AppLog.Warn("Backup", $"Importados {restored} ficheiros; cópia das definições anteriores: {Path.GetFileName(safety)}", toUi: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, Loc.Pick("Importar definições", "Import settings"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        // Restart without saving: the running instance would otherwise overwrite the imported files on exit.
        Process.Start(new ProcessStartInfo(Environment.ProcessPath)
        {
            Arguments = $"{Elevation.RestartFromArgument} {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}",
            UseShellExecute = true
        });
        Environment.Exit(0);
    }
}
