using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace BetterJoyForCemu;

/// <summary>A running app that can grab the controller or duplicate its input, with a fix hint.</summary>
public sealed record InputConflict(string ProcessName, string DisplayName, string Hint);

/// <summary>
/// Detects apps that commonly fight BetterJoy for the physical controller or create double input
/// (Steam Input, DS4Windows, reWASD, x360ce...) and the drivers BetterJoy depends on.
/// </summary>
public static class ConflictDetector
{
    private static readonly InputConflict[] KnownConflicts =
    {
        new("steam", "Steam", Loc.Pick(
            "Steam Input pode abrir o Pro Controller primeiro. Em Steam → Definições → Comando, desative " +
            "'Suporte de configuração Nintendo Switch' ou ative a ocultação HidHide.",
            "Steam Input may grab the Pro Controller first. In Steam → Settings → Controller, turn off " +
            "'Nintendo Switch configuration support' or enable HidHide hiding.")),
        new("DS4Windows", "DS4Windows", Loc.Pick("Feche o DS4Windows ou exclua o comando Nintendo nas definições dele.",
            "Close DS4Windows or exclude the Nintendo controller in its settings.")),
        new("reWASD", "reWASD", Loc.Pick("Feche o reWASD ou desative o mapeamento do comando Nintendo.",
            "Close reWASD or disable its mapping for the Nintendo controller.")),
        new("reWASDEngine", Loc.Pick("reWASD (motor)", "reWASD (engine)"), Loc.Pick("Pare o serviço/motor do reWASD enquanto usa o BetterJoy.",
            "Stop the reWASD service/engine while using BetterJoy.")),
        new("x360ce", "x360ce", Loc.Pick("Feche o x360ce: cria um segundo comando virtual.",
            "Close x360ce: it creates a second virtual controller.")),
        new("JoyToKey", "JoyToKey", Loc.Pick("Feche o JoyToKey para evitar teclas duplicadas.",
            "Close JoyToKey to avoid duplicate key presses.")),
        new("DSX", "DSX (DualSenseX)", Loc.Pick("Feche o DSX: pode criar outro comando virtual.",
            "Close DSX: it may create another virtual controller.")),
    };

    /// <summary>Known conflicting apps that are running right now.</summary>
    public static IReadOnlyList<InputConflict> FindRunningConflicts()
    {
        var found = new List<InputConflict>();
        foreach (InputConflict conflict in KnownConflicts)
        {
            Process[] procs = Process.GetProcessesByName(conflict.ProcessName);
            try
            {
                if (procs.Length > 0) found.Add(conflict);
            }
            finally
            {
                foreach (Process p in procs) p.Dispose();
            }
        }
        return found;
    }

    /// <summary>Human-readable report: running conflicts plus ViGEmBus / HidHide state, for a message box.</summary>
    public static string BuildReport(IReadOnlyList<InputConflict> conflicts)
    {
        var sb = new StringBuilder();
        if (conflicts.Count == 0)
        {
            sb.AppendLine(Loc.Pick("Nenhuma app em conflito detetada.", "No conflicting apps detected."));
        }
        else
        {
            sb.AppendLine(Loc.Pick("Apps que podem causar input duplicado ou bloquear o comando:", "Apps that may cause double input or block the controller:"));
            sb.AppendLine();
            foreach (InputConflict c in conflicts)
            {
                sb.AppendLine($"• {c.DisplayName}: {c.Hint}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("ViGEmBus: " + (Program.emClient != null
            ? "OK"
            : Loc.Pick("em falta — instale a partir da pasta Drivers", "missing — install it from the Drivers folder")));
        sb.AppendLine("HidHide: " + (HidHideHelper.IsInstalled()
            ? Loc.Pick("instalado", "installed")
            : Loc.Pick("não instalado (opcional, evita input duplicado)", "not installed (optional, prevents double input)")));
        sb.AppendLine(Loc.Pick("Ocultação automática HidHide: ", "Automatic HidHide hiding: ") +
            (AppSettings.GetBool("AutoHideWithHidHide", false) ? Loc.Pick("ligada", "on") : Loc.Pick("desligada", "off")));
        return sb.ToString();
    }

    /// <summary>Short status-bar text, e.g. "⚠ Steam" or "⚠ 2 conflitos".</summary>
    public static string ShortLabel(IReadOnlyList<InputConflict> conflicts) => conflicts.Count switch
    {
        0 => string.Empty,
        1 => "⚠ " + conflicts[0].DisplayName,
        _ => Loc.Pick($"⚠ {conflicts.Count} conflitos", $"⚠ {conflicts.Count} conflicts")
    };
}
