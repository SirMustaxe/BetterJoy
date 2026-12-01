using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>New-version check: once a day at startup, or on demand from the Notifications menu.</summary>
public partial class MainForm
{
    /// <summary>Background check at startup (silent unless a newer version exists).</summary>
    private void StartUpdateCheck()
    {
        if (!UpdateChecker.AutoCheckDue()) return;
        _ = CheckForUpdatesAsync(manual: false);
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        UpdateInfo update;
        try
        {
            update = await UpdateChecker.CheckAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            AppLog.Warn("Updates", Loc.Pick("Não foi possível verificar novas versões", "Could not check for new versions"), ex, toUi: manual);
            return;
        }

        if (IsDisposed) return;
        if (update == null)
        {
            if (manual)
            {
                MessageBox.Show(this,
                    Loc.Pick($"Tem a versão mais recente ({UpdateChecker.CurrentVersion}).",
                        $"You have the latest version ({UpdateChecker.CurrentVersion})."),
                    "BetterJoy", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        AppendTextBox(Loc.Pick($"Nova versão disponível: {update.Version} ({update.PageUrl})\r\n",
            $"New version available: {update.Version} ({update.PageUrl})\r\n"));
        Notifications.UpdateAvailable(update.Version.ToString(), () => OpenReleasePage(update));
        if (manual) OpenReleasePageWithPrompt(update);
    }

    private void OpenReleasePageWithPrompt(UpdateInfo update)
    {
        DialogResult answer = MessageBox.Show(this,
            Loc.Pick($"Está disponível a versão {update.Version} (tem a {UpdateChecker.CurrentVersion}).\r\n\r\nAbrir a página da versão?",
                $"Version {update.Version} is available (you have {UpdateChecker.CurrentVersion}).\r\n\r\nOpen the release page?"),
            "BetterJoy", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer == DialogResult.Yes) OpenReleasePage(update);
    }

    private void OpenReleasePage(UpdateInfo update)
    {
        try
        {
            Process.Start(new ProcessStartInfo(update.PageUrl) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            AppLog.Warn("Updates", Loc.Pick("Não foi possível abrir o browser", "Could not open the browser"), ex);
        }
    }
}
