using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>
/// Closing the window by accident: the X button asks whether to minimise to the tray or really exit (and warns
/// when controllers are connected, since closing stops them working in games). The answer can be remembered.
/// "Exit" from the tray menu asks only when controllers are connected.
/// </summary>
public partial class MainForm
{
    /// <summary>Set before closing on purpose (tray "Exit", restart as admin...), so no prompt is shown.</summary>
    private bool _exitConfirmed;

    /// <summary>Returns true when the window should really close; false keeps BetterJoy running.</summary>
    private bool ConfirmCloseFromWindow(FormClosingEventArgs e)
    {
        // Only the user's own close (X, Alt+F4). Windows shutdown/logoff and Task Manager must never be blocked.
        if (_exitConfirmed || e.CloseReason != CloseReason.UserClosing) return true;

        CloseButtonAction action = Confirm.CloseAction;
        if (action == CloseButtonAction.Ask) action = AskCloseAction();

        switch (action)
        {
            case CloseButtonAction.Exit:
                return true;
            case CloseButtonAction.MinimizeToTray:
                HideToTray();
                ShowNotification(new AppNotification("BetterJoy",
                    Loc.Pick("Continua a correr na bandeja. Use o ícone para abrir ou sair.",
                        "Still running in the tray. Use the icon to open or exit."), NotifyKind.Info, ShowFromTray));
                return false;
            default:
                return false; // cancelled
        }
    }

    /// <summary>Tray / minimise / cancel dialog; returns Ask when the user cancelled.</summary>
    private CloseButtonAction AskCloseAction()
    {
        int connected = Confirm.ConnectedControllers();
        string text = connected > 0
            ? Loc.Pick($"Tem {connected} comando(s) ligado(s). Se fechar o BetterJoy, deixam de funcionar nos jogos " +
                       "(os comandos virtuais Xbox/DS4 e o giroscópio para emuladores param).",
                       $"{connected} controller(s) connected. Closing BetterJoy stops them working in games " +
                       "(virtual Xbox/DS4 pads and gyro for emulators stop).")
            : Loc.Pick("Pode deixá-lo na bandeja para os comandos ligarem logo que os acordar.",
                       "You can keep it in the tray so controllers connect as soon as you wake them.");

        var tray = new TaskDialogButton(Loc.Pick("Minimizar para a bandeja", "Minimize to tray"));
        var exit = new TaskDialogButton(Loc.Pick("Fechar o BetterJoy", "Close BetterJoy"));
        var cancel = TaskDialogButton.Cancel;
        var page = new TaskDialogPage
        {
            Caption = "BetterJoy",
            Heading = Loc.Pick("Fechar o BetterJoy?", "Close BetterJoy?"),
            Text = text,
            Icon = connected > 0 ? TaskDialogIcon.Warning : TaskDialogIcon.Information,
            Buttons = { tray, exit, cancel },
            DefaultButton = tray,
            AllowCancel = true,
            Verification = new TaskDialogVerificationCheckBox(Loc.Pick("Lembrar a minha escolha", "Remember my choice")),
            Footnote = new TaskDialogFootnote(Loc.Pick("Pode mudar isto em Notificações ▾ → Ao fechar a janela.",
                "You can change this in Notifications ▾ → When closing the window."))
        };

        TaskDialogButton result = TaskDialog.ShowDialog(Handle, page);
        CloseButtonAction chosen = result == tray ? CloseButtonAction.MinimizeToTray
            : result == exit ? CloseButtonAction.Exit
            : CloseButtonAction.Ask;
        if (chosen != CloseButtonAction.Ask && page.Verification.Checked) Confirm.CloseAction = chosen;
        return chosen;
    }

    /// <summary>"Exit" from the tray menu: asks only when controllers are connected.</summary>
    private bool ConfirmExitFromTray()
    {
        int connected = Confirm.ConnectedControllers();
        if (connected == 0) return true;
        return Confirm.Ask(this,
            Loc.Pick("Sair do BetterJoy?", "Exit BetterJoy?"),
            Loc.Pick($"Tem {connected} comando(s) ligado(s); deixam de funcionar nos jogos.",
                $"{connected} controller(s) connected; they will stop working in games."),
            Loc.Pick("Sair", "Exit"));
    }

    /// <summary>"Power off all" (button and tray menu), confirmed first.</summary>
    private void PowerOffAllWithConfirmation()
    {
        int connected = Confirm.ConnectedControllers();
        if (connected == 0) return;
        string what = Loc.Pick($"todos os comandos ({connected})", $"all controllers ({connected})");
        if (Confirm.PowerOff(this, what)) Program.mgr?.PowerOffAll();
    }

    /// <summary>Menu items for the close-button behaviour and the power-off confirmation.</summary>
    private ToolStripMenuItem BuildConfirmationsMenu()
    {
        var root = new ToolStripMenuItem(Loc.Pick("Ao fechar a janela", "When closing the window"));
        (CloseButtonAction Action, string Label)[] options =
        {
            (CloseButtonAction.Ask, Loc.Pick("Perguntar", "Ask")),
            (CloseButtonAction.MinimizeToTray, Loc.Pick("Minimizar para a bandeja", "Minimize to tray")),
            (CloseButtonAction.Exit, Loc.Pick("Fechar o BetterJoy", "Close BetterJoy")),
        };
        foreach (var (action, label) in options)
        {
            var item = new ToolStripMenuItem(label) { Tag = action };
            item.Click += (_, _) => Confirm.CloseAction = action;
            root.DropDownItems.Add(item);
        }
        // Reflect the current setting each time the submenu opens.
        root.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in root.DropDownItems) i.Checked = (CloseButtonAction)i.Tag == Confirm.CloseAction;
        };
        return root;
    }

    private ToolStripMenuItem BuildPowerOffConfirmItem()
    {
        var item = new ToolStripMenuItem(Loc.Pick("Confirmar antes de desligar comandos", "Confirm before powering off controllers"))
        {
            CheckOnClick = true,
            Checked = AppSettings.GetBool(Confirm.PowerOffKey, true)
        };
        item.CheckedChanged += (_, _) => AppSettings.SetAndSave(Confirm.PowerOffKey, item.Checked.ToString().ToLowerInvariant());
        return item;
    }
}
