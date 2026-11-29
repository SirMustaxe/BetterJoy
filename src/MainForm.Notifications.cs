using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterJoyForCemu.Controller;
using BetterJoyForCemu.Properties;

namespace BetterJoyForCemu;

/// <summary>Notifications, Sync-mode pairing offers and the HidHide admin restart.</summary>
public partial class MainForm
{
    private const int BalloonTimeoutMs = 5000;

    /// <summary>Shows a notification as a Windows notification (tray balloon / toast) and logs it.</summary>
    private void ShowNotification(AppNotification n)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action<AppNotification>(ShowNotification), n);
            return;
        }
        ToolTipIcon icon = n.Kind switch
        {
            NotifyKind.Error => ToolTipIcon.Error,
            NotifyKind.Warning => ToolTipIcon.Warning,
            _ => ToolTipIcon.Info
        };
        notifyIcon.ShowBalloonTip(BalloonTimeoutMs, n.Title, n.Text, icon);
        AppendTextBox($"[{n.Title}] {n.Text}\r\n");
    }

    /// <summary>HidHide only lets BetterJoy whitelist itself and cloak devices when elevated.</summary>
    private void OfferRestartAsAdministrator()
    {
        DialogResult answer = MessageBox.Show(this,
            "Para ocultar o comando de outras apps, o HidHide precisa que o BetterJoy corra como administrador.\r\n\r\n" +
            "Reiniciar o BetterJoy como administrador agora?",
            "HidHide", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        if (Elevation.TryRestartAsAdministrator(out string error))
        {
            Program.Stop();
            Close();
            Environment.Exit(0);
        }
        else
        {
            AppendTextBox($"HidHide: {error}\r\n");
        }
    }

    private void OnSyncModeController(BluetoothDeviceEntry dev)
    {
        AppendTextBox($"[BT] Comando em modo Sync encontrado: {dev.Name} ({dev.FormattedMac})\r\n");
        if (Visible && WindowState != FormWindowState.Minimized)
        {
            OfferPairing(dev);
            return;
        }
        // In the tray: notify; clicking the notification opens the window and offers pairing.
        _pendingSync = dev;
        Notifications.SyncModeController(dev.Name);
    }

    private async void OfferPairing(BluetoothDeviceEntry dev)
    {
        DialogResult answer = MessageBox.Show(this,
            $"\"{dev.Name}\" está em modo Sync perto deste PC.\r\n\r\nEmparelhar agora? (desligue o cabo USB do comando)",
            "Novo comando encontrado", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        IntPtr hwnd = Handle;
        AppendTextBox($"[BT] A emparelhar {dev.Name}…\r\n");
        var (ok, msg) = await Task.Run(() => BluetoothManager.PairAndConnect(dev.Address, hwnd));
        AppendTextBox($"[BT] {dev.Name}: {msg}\r\n");
        Notifications.PairingResult(dev.Name, ok, msg);
        if (ok)
        {
            await Task.Run(() => Program.mgr?.CheckForNewControllers());
        }
        else
        {
            _syncWatcher?.Forget(dev.Address);
        }
    }

    private ContextMenuStrip BuildNotificationsMenu()
    {
        var menu = new ContextMenuStrip();
        (string Key, string Label, bool Default)[] options =
        {
            (Notifications.BatteryKey, "Bateria fraca / carregada", true),
            (Notifications.ConnectionKey, "Comando ligado / desligado / emparelhado", true),
            (Notifications.ConflictsKey, "Apps em conflito (Steam, DS4Windows…)", true),
            (Notifications.ProfileKey, "Troca de perfil", false),
        };
        foreach (var (key, label, def) in options)
        {
            var item = new ToolStripMenuItem(label) { CheckOnClick = true, Checked = AppSettings.GetBool(key, def) };
            item.CheckedChanged += (_, _) => AppSettings.SetAndSave(key, item.Checked.ToString().ToLowerInvariant());
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        var sync = new ToolStripMenuItem("Detetar comandos em modo Sync (oferecer emparelhamento)")
        {
            CheckOnClick = true,
            Checked = AppSettings.GetBool(SyncModeWatcher.SettingKey, true)
        };
        sync.CheckedChanged += (_, _) => AppSettings.SetAndSave(SyncModeWatcher.SettingKey, sync.Checked.ToString().ToLowerInvariant());
        menu.Items.Add(sync);
        var test = new ToolStripMenuItem("Testar notificação");
        test.Click += (_, _) => ShowNotification(new AppNotification("BetterJoy", "As notificações estão a funcionar.", NotifyKind.Info));
        menu.Items.Add(test);
        return menu;
    }
}
