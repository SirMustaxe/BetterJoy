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
        var export = new ToolStripMenuItem("Exportar definições…");
        export.Click += (_, _) => ExportSettings();
        var import = new ToolStripMenuItem("Importar definições…");
        import.Click += (_, _) => ImportSettings();
        menu.Items.AddRange(new ToolStripItem[] { export, import });
        return menu;
    }

    private void ExportSettings()
    {
        using var dlg = new SaveFileDialog
        {
            Title = "Exportar definições do BetterJoy",
            Filter = $"Cópia de segurança BetterJoy (*{SettingsBackup.Extension})|*{SettingsBackup.Extension}",
            FileName = $"BetterJoy_{DateTime.Now:yyyy-MM-dd}{SettingsBackup.Extension}"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Config.Save(); // flush pending 'settings' changes first
        try
        {
            int files = SettingsBackup.Export(dlg.FileName);
            AppendTextBox($"Definições exportadas ({files} ficheiros): {dlg.FileName}\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Exportar definições", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ImportSettings()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Importar definições do BetterJoy",
            Filter = $"Cópia de segurança BetterJoy (*{SettingsBackup.Extension})|*{SettingsBackup.Extension}"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        DialogResult answer = MessageBox.Show(this,
            "As definições atuais vão ser substituídas (é guardada uma cópia antes) e o BetterJoy vai reiniciar.\r\n\r\nContinuar?",
            "Importar definições", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        try
        {
            var (safety, restored) = SettingsBackup.Import(dlg.FileName);
            AppLog.Warn("Backup", $"Importados {restored} ficheiros; cópia das definições anteriores: {Path.GetFileName(safety)}", toUi: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "Importar definições", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
