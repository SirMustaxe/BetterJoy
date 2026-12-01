using System;
using System.Collections.Generic;

namespace BetterJoyForCemu;

public enum NotifyKind
{
    Info,
    Warning,
    Error
}

/// <summary>A notification ready to show (title + text + severity).</summary>
/// <summary>A notification ready to show; <paramref name="OnClick"/> runs if the user clicks it.</summary>
public sealed record AppNotification(string Title, string Text, NotifyKind Kind, Action OnClick = null);

/// <summary>Battery state of one controller as seen by <see cref="BatteryAlertPolicy"/>.</summary>
public enum BatteryAlert
{
    None,
    Low,
    Critical,
    Charged
}

/// <summary>
/// Decides when a battery reading deserves an alert. Pure logic (no UI), so it is unit-tested.
/// Each alert fires once per discharge: Low at 25% (level 1), Critical at 0–10% (level 0),
/// Charged when a charging controller reaches 100%. Plugging in a charger re-arms the alerts.
/// </summary>
public sealed class BatteryAlertPolicy
{
    private sealed class State
    {
        public bool LowSent;
        public bool CriticalSent;
        public bool ChargedSent;
        public bool WasCharging;
    }

    private readonly Dictionary<string, State> _states = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="level">Controller battery level 0–4 (0 = empty/critical, 1 = low, 4 = full).</param>
    public BatteryAlert Evaluate(string controllerId, int level, bool charging)
    {
        if (string.IsNullOrWhiteSpace(controllerId)) return BatteryAlert.None;
        if (!_states.TryGetValue(controllerId, out State s))
        {
            s = new State();
            _states[controllerId] = s;
        }

        if (charging)
        {
            if (!s.WasCharging)
            {
                // New charge cycle: discharge alerts may fire again later.
                s.LowSent = false;
                s.CriticalSent = false;
                s.ChargedSent = false;
            }
            s.WasCharging = true;
            if (level >= 4 && !s.ChargedSent)
            {
                s.ChargedSent = true;
                return BatteryAlert.Charged;
            }
            return BatteryAlert.None;
        }

        s.WasCharging = false;
        if (level <= 0 && !s.CriticalSent)
        {
            s.CriticalSent = true;
            s.LowSent = true; // do not follow a critical alert with a "low" one
            return BatteryAlert.Critical;
        }
        if (level == 1 && !s.LowSent)
        {
            s.LowSent = true;
            return BatteryAlert.Low;
        }
        return BatteryAlert.None;
    }
}

/// <summary>
/// App-wide notifications (Windows notification balloons via the tray icon). Producers call the
/// helpers below from any thread; MainForm subscribes to <see cref="Raised"/> and displays them.
/// Each category can be switched off in the settings; identical messages within
/// <see cref="DuplicateWindow"/> are dropped so reconnect loops do not spam the desktop.
/// </summary>
public static class Notifications
{
    public const string BatteryKey = "NotifyBattery";
    public const string ConnectionKey = "NotifyConnection";
    public const string ConflictsKey = "NotifyConflicts";
    public const string ProfileKey = "NotifyProfile";

    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(10);
    private static readonly object Sync = new();
    private static readonly Dictionary<string, DateTime> LastShown = new();
    private static readonly BatteryAlertPolicy BatteryPolicy = new();

    public static event Action<AppNotification> Raised;

    private static void Raise(string settingKey, bool defaultOn, AppNotification n)
    {
        if (!AppSettings.GetBool(settingKey, defaultOn)) return;
        lock (Sync)
        {
            string key = n.Title + "|" + n.Text;
            DateTime now = DateTime.UtcNow;
            if (LastShown.TryGetValue(key, out DateTime last) && now - last < DuplicateWindow) return;
            LastShown[key] = now;
        }
        Raised?.Invoke(n);
    }

    /// <summary>Checks one controller's battery; on low/critical also gives a short rumble on the controller.</summary>
    public static void CheckBattery(Joycon controller, JoyconTelemetry t)
    {
        BatteryAlert alert;
        lock (Sync) alert = BatteryPolicy.Evaluate(t.SerialNumber, t.BatteryRaw, t.IsCharging);
        switch (alert)
        {
            case BatteryAlert.Low:
                Raise(BatteryKey, true, new AppNotification(Loc.Pick("Bateria fraca", "Low battery"),
                    Loc.Pick($"{t.DisplayName}: bateria a 25%. Ligue o carregador em breve.", $"{t.DisplayName}: battery at 25%. Plug in the charger soon."), NotifyKind.Warning));
                PulseRumble(controller, pulses: 1);
                break;
            case BatteryAlert.Critical:
                Raise(BatteryKey, true, new AppNotification(Loc.Pick("Bateria crítica", "Critical battery"),
                    Loc.Pick($"{t.DisplayName}: bateria quase vazia — o comando vai desligar-se.", $"{t.DisplayName}: battery almost empty — the controller will turn off."), NotifyKind.Error));
                PulseRumble(controller, pulses: 2);
                break;
            case BatteryAlert.Charged:
                Raise(BatteryKey, true, new AppNotification(Loc.Pick("Carregamento completo", "Fully charged"),
                    Loc.Pick($"{t.DisplayName}: bateria a 100%.", $"{t.DisplayName}: battery at 100%."), NotifyKind.Info));
                break;
        }
    }

    /// <summary>Battery alert for controllers BetterJoy only monitors (e.g. Xbox via XInput).</summary>
    public static void CheckBattery(string id, string name, int level, bool charging)
    {
        BatteryAlert alert;
        lock (Sync) alert = BatteryPolicy.Evaluate(id, level, charging);
        string text = alert switch
        {
            BatteryAlert.Low => Loc.Pick($"{name}: bateria fraca.", $"{name}: low battery."),
            BatteryAlert.Critical => Loc.Pick($"{name}: bateria quase vazia.", $"{name}: battery almost empty."),
            BatteryAlert.Charged => Loc.Pick($"{name}: bateria carregada.", $"{name}: battery charged."),
            _ => null
        };
        if (text == null) return;
        NotifyKind kind = alert == BatteryAlert.Critical ? NotifyKind.Error : alert == BatteryAlert.Low ? NotifyKind.Warning : NotifyKind.Info;
        Raise(BatteryKey, true, new AppNotification(alert == BatteryAlert.Charged ? Loc.Pick("Carregamento completo", "Fully charged") : Loc.Pick("Bateria", "Battery"), text, kind));
    }

    public static void ControllerConnected(string name, string transport) =>
        Raise(ConnectionKey, true, new AppNotification(Loc.Pick("Comando ligado", "Controller connected"), $"{name} ({transport})", NotifyKind.Info));

    public static void ControllerDisconnected(string name) =>
        Raise(ConnectionKey, true, new AppNotification(Loc.Pick("Comando desligado", "Controller disconnected"), name, NotifyKind.Info));

    public static void PairingResult(string name, bool ok, string message) =>
        Raise(ConnectionKey, true, new AppNotification(ok ? Loc.Pick("Emparelhado", "Paired") : Loc.Pick("Falha no emparelhamento", "Pairing failed"),
            ok ? Loc.Pick($"{name} está pronto a usar.", $"{name} is ready to use.") : $"{name}: {message}", ok ? NotifyKind.Info : NotifyKind.Warning));

    public static void ConflictDetected(string appName) =>
        Raise(ConflictsKey, true, new AppNotification(Loc.Pick("Possível input duplicado", "Possible double input"),
            Loc.Pick($"{appName} está aberto e pode interferir com o comando. Clique no aviso na barra de estado.", $"{appName} is running and may interfere with the controller. Click the warning in the status bar."), NotifyKind.Warning));

    public static void ProfileChanged(string controllerName, string profileName) =>
        Raise(ProfileKey, false, new AppNotification(Loc.Pick("Perfil alterado", "Profile changed"),
            string.IsNullOrEmpty(controllerName) ? profileName : $"{controllerName}: {profileName}", NotifyKind.Info));

    public static void SyncModeController(string name, Action onClick) =>
        Raise(ConnectionKey, true, new AppNotification(Loc.Pick("Comando em modo Sync", "Controller in Sync mode"),
            Loc.Pick($"{name} está pronto a emparelhar. Clique aqui para o adicionar.", $"{name} is ready to pair. Click here to add it."),
            NotifyKind.Info, onClick));

    public const string UpdatesKey = "NotifyUpdates";

    public static void UpdateAvailable(string version, Action onClick) =>
        Raise(UpdatesKey, true, new AppNotification(Loc.Pick("Nova versão do BetterJoy", "New BetterJoy version"),
            Loc.Pick($"A versão {version} está disponível. Clique aqui para a ver.", $"Version {version} is available. Click here to see it."),
            NotifyKind.Info, onClick));

    /// <summary>Auto power-off is about to happen; clicking the notification keeps the controller on.</summary>
    public static void InactivityWarning(string name, Action keepOn) =>
        Raise(ConnectionKey, true, new AppNotification(Loc.Pick("Comando inativo", "Controller idle"),
            Loc.Pick($"{name} desliga-se dentro de 1 minuto por inatividade. Carregue num botão (ou clique aqui) para continuar.",
                $"{name} turns off in 1 minute due to inactivity. Press a button (or click here) to keep it on."),
            NotifyKind.Warning, keepOn));

    public static void PulseRumble(Joycon controller, int pulses)
    {
        if (controller == null) return;
        System.Threading.Tasks.Task.Run(async () =>
        {
            for (int i = 0; i < pulses; i++)
            {
                controller.SetRumble(160f, 320f, 0.7f);
                await System.Threading.Tasks.Task.Delay(180);
                controller.SetRumble(160f, 320f, 0f);
                await System.Threading.Tasks.Task.Delay(150);
            }
        });
    }
}
