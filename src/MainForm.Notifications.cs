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
        // Only the latest balloon's action applies (a click on a newer balloon must not run an older action).
        _balloonClick = n.OnClick;
        notifyIcon.ShowBalloonTip(BalloonTimeoutMs, n.Title, n.Text, icon);
        AppendTextBox($"[{n.Title}] {n.Text}\r\n");
    }

    private Action _balloonClick;

    private void OnBalloonClicked()
    {
        Action action = _balloonClick;
        _balloonClick = null;
        action?.Invoke();
    }

    /// <summary>HidHide only lets BetterJoy whitelist itself and cloak devices when elevated.</summary>
    private void OfferRestartAsAdministrator()
    {
        DialogResult answer = MessageBox.Show(this,
            Loc.Pick("Para ocultar o comando de outras apps, o HidHide precisa que o BetterJoy corra como administrador.\r\n\r\n", "To hide the controller from other apps, HidHide needs BetterJoy to run as administrator.\r\n\r\n") +
            Loc.Pick("Reiniciar o BetterJoy como administrador agora?", "Restart BetterJoy as administrator now?"),
            "HidHide", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        if (Elevation.TryRestartAsAdministrator(out string error))
        {
            _exitConfirmed = true;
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
        AppendTextBox(Loc.Pick($"[BT] Comando em modo Sync encontrado: {dev.Name} ({dev.FormattedMac})\r\n", $"[BT] Controller in Sync mode found: {dev.Name} ({dev.FormattedMac})\r\n"));
        if (Visible && WindowState != FormWindowState.Minimized)
        {
            OfferPairing(dev);
            return;
        }
        // In the tray: notify; clicking the notification opens the window and offers pairing.
        Notifications.SyncModeController(dev.Name, () =>
        {
            ShowFromTray();
            OfferPairing(dev);
        });
    }

    private async void OfferPairing(BluetoothDeviceEntry dev)
    {
        DialogResult answer = MessageBox.Show(this,
            Loc.Pick($"\"{dev.Name}\" está em modo Sync perto deste PC.\r\n\r\nEmparelhar agora? (desligue o cabo USB do comando)", $"\"{dev.Name}\" is in Sync mode near this PC.\r\n\r\nPair now? (unplug the controller's USB cable)"),
            Loc.Pick("Novo comando encontrado", "New controller found"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        IntPtr hwnd = Handle;
        AppendTextBox(Loc.Pick($"[BT] A emparelhar {dev.Name}…\r\n", $"[BT] Pairing {dev.Name}…\r\n"));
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
            (Notifications.BatteryKey, Loc.Pick("Bateria fraca / carregada", "Low / charged battery"), true),
            (Notifications.ConnectionKey, Loc.Pick("Comando ligado / desligado / emparelhado", "Controller connected / disconnected / paired"), true),
            (Notifications.ConflictsKey, Loc.Pick("Apps em conflito (Steam, DS4Windows…)", "Conflicting apps (Steam, DS4Windows…)"), true),
            (Notifications.ProfileKey, Loc.Pick("Troca de perfil", "Profile switch"), false),
        };
        foreach (var (key, label, def) in options)
        {
            var item = new ToolStripMenuItem(label) { CheckOnClick = true, Checked = AppSettings.GetBool(key, def) };
            item.CheckedChanged += (_, _) => AppSettings.SetAndSave(key, item.Checked.ToString().ToLowerInvariant());
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        var sync = new ToolStripMenuItem(Loc.Pick("Detetar comandos em modo Sync (oferecer emparelhamento)", "Detect controllers in Sync mode (offer pairing)"))
        {
            CheckOnClick = true,
            Checked = AppSettings.GetBool(SyncModeWatcher.SettingKey, true)
        };
        sync.CheckedChanged += (_, _) => AppSettings.SetAndSave(SyncModeWatcher.SettingKey, sync.Checked.ToString().ToLowerInvariant());
        menu.Items.Add(sync);

        menu.Items.Add(new ToolStripSeparator());
        var autoUpdate = new ToolStripMenuItem(Loc.Pick("Verificar novas versões ao arrancar (1x por dia)", "Check for new versions at startup (once a day)"))
        {
            CheckOnClick = true,
            Checked = AppSettings.GetBool(UpdateChecker.EnabledKey, true)
        };
        autoUpdate.CheckedChanged += (_, _) => AppSettings.SetAndSave(UpdateChecker.EnabledKey, autoUpdate.Checked.ToString().ToLowerInvariant());
        menu.Items.Add(autoUpdate);
        var checkNow = new ToolStripMenuItem(Loc.Pick($"Procurar atualizações agora (versão {UpdateChecker.CurrentVersion})",
            $"Check for updates now (version {UpdateChecker.CurrentVersion})"));
        checkNow.Click += async (_, _) => await CheckForUpdatesAsync(manual: true);
        menu.Items.Add(checkNow);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(BuildConfirmationsMenu());
        ToolStripMenuItem powerOffConfirm = BuildPowerOffConfirmItem();
        menu.Items.Add(powerOffConfirm);
        // "Don't ask again" in a dialog changes the setting: keep the tick in sync each time the menu opens.
        menu.Opening += (_, _) => powerOffConfirm.Checked = AppSettings.GetBool(Confirm.PowerOffKey, true);

        menu.Items.Add(new ToolStripSeparator());
        var test = new ToolStripMenuItem(Loc.Pick("Testar notificação", "Test notification"));
        test.Click += (_, _) => ShowNotification(new AppNotification("BetterJoy", Loc.Pick("As notificações estão a funcionar.", "Notifications are working."), NotifyKind.Info));
        menu.Items.Add(test);
        return menu;
    }
}
