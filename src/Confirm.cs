using System.Linq;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>What the window's close button (X) does.</summary>
public enum CloseButtonAction
{
    Ask,
    MinimizeToTray,
    Exit
}

/// <summary>
/// Confirmation prompts for actions that are easy to trigger by accident (closing the app, powering controllers off,
/// removing a pairing, resetting calibration). Native Windows task dialogs; some offer "Don't ask again", stored in
/// a setting so it can be switched back on from the Notifications menu.
/// </summary>
public static class Confirm
{
    public const string PowerOffKey = "ConfirmPowerOff";
    public const string CloseActionKey = "CloseButtonAction";

    public static CloseButtonAction CloseAction
    {
        get => AppSettings.GetString(CloseActionKey, "ask").ToLowerInvariant() switch
        {
            "tray" => CloseButtonAction.MinimizeToTray,
            "exit" => CloseButtonAction.Exit,
            _ => CloseButtonAction.Ask
        };
        set => AppSettings.SetAndSave(CloseActionKey, value switch
        {
            CloseButtonAction.MinimizeToTray => "tray",
            CloseButtonAction.Exit => "exit",
            _ => "ask"
        });
    }

    /// <summary>Controllers currently in use (Nintendo + PlayStation).</summary>
    public static int ConnectedControllers()
    {
        int nintendo = Program.mgr?.j?.ToArray().Count(x => x.state > Joycon.state_.DROPPED) ?? 0;
        int sony = Program.sony?.Pads.Count(p => !p.Dropped) ?? 0;
        return nintendo + sony;
    }

    /// <summary>
    /// Yes/Cancel question. With <paramref name="skipSettingKey"/>, the dialog offers "Don't ask again" and is skipped
    /// (returns true) while that setting is false. Cancel is the default button, so Enter never confirms by accident.
    /// </summary>
    public static bool Ask(IWin32Window owner, string heading, string text, string confirmText, string skipSettingKey = null,
        TaskDialogIcon icon = null)
    {
        if (skipSettingKey != null && !AppSettings.GetBool(skipSettingKey, true)) return true;

        var confirm = new TaskDialogButton(confirmText);
        var cancel = TaskDialogButton.Cancel;
        var page = new TaskDialogPage
        {
            Caption = "BetterJoy",
            Heading = heading,
            Text = text,
            Icon = icon ?? TaskDialogIcon.Warning,
            Buttons = { confirm, cancel },
            DefaultButton = cancel,
            AllowCancel = true,
            Verification = skipSettingKey == null
                ? null
                : new TaskDialogVerificationCheckBox(Loc.Pick("Não voltar a perguntar", "Don't ask again"))
        };

        TaskDialogButton result = owner is Control c && c.IsHandleCreated
            ? TaskDialog.ShowDialog(c.Handle, page)
            : TaskDialog.ShowDialog(page);
        bool confirmed = result == confirm;
        if (confirmed && skipSettingKey != null && page.Verification?.Checked == true)
        {
            AppSettings.SetAndSave(skipSettingKey, "false");
        }
        return confirmed;
    }

    /// <summary>Asks before powering off one or more controllers (with "Don't ask again").</summary>
    public static bool PowerOff(IWin32Window owner, string what) => Ask(owner,
        Loc.Pick($"Desligar {what}?", $"Power off {what}?"),
        Loc.Pick("O comando desliga-se e deixa de funcionar nos jogos até carregar num botão para o voltar a ligar.",
            "The controller turns off and stops working in games until you press a button to wake it."),
        Loc.Pick("Desligar", "Power off"), PowerOffKey);
}
