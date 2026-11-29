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
        new("steam", "Steam",
            "Steam Input pode abrir o Pro Controller primeiro. Em Steam → Definições → Comando, desative " +
            "'Suporte de configuração Nintendo Switch' ou ative a ocultação HidHide."),
        new("DS4Windows", "DS4Windows", "Feche o DS4Windows ou exclua o comando Nintendo nas definições dele."),
        new("reWASD", "reWASD", "Feche o reWASD ou desative o mapeamento do comando Nintendo."),
        new("reWASDEngine", "reWASD (motor)", "Pare o serviço/motor do reWASD enquanto usa o BetterJoy."),
        new("x360ce", "x360ce", "Feche o x360ce: cria um segundo comando virtual."),
        new("JoyToKey", "JoyToKey", "Feche o JoyToKey para evitar teclas duplicadas."),
        new("DSX", "DSX (DualSenseX)", "Feche o DSX: pode criar outro comando virtual."),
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
            sb.AppendLine("Nenhuma app em conflito detetada.");
        }
        else
        {
            sb.AppendLine("Apps que podem causar input duplicado ou bloquear o comando:");
            sb.AppendLine();
            foreach (InputConflict c in conflicts)
            {
                sb.AppendLine($"• {c.DisplayName}: {c.Hint}");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"ViGEmBus: {(Program.emClient != null ? "OK" : "em falta — instale a partir da pasta Drivers")}");
        sb.AppendLine($"HidHide: {(HidHideHelper.IsInstalled() ? "instalado" : "não instalado (opcional, evita input duplicado)")}");
        sb.AppendLine($"Ocultação automática HidHide: {(AppSettings.GetBool("AutoHideWithHidHide", false) ? "ligada" : "desligada")}");
        return sb.ToString();
    }

    /// <summary>Short status-bar text, e.g. "⚠ Steam" or "⚠ 2 conflitos".</summary>
    public static string ShortLabel(IReadOnlyList<InputConflict> conflicts) => conflicts.Count switch
    {
        0 => string.Empty,
        1 => "⚠ " + conflicts[0].DisplayName,
        _ => $"⚠ {conflicts.Count} conflitos"
    };
}
