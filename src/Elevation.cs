using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;

namespace BetterJoyForCemu;

/// <summary>Administrator check and "restart as administrator" (needed for HidHide cloaking).</summary>
public static class Elevation
{
    /// <summary>Passed to the elevated instance so it waits for this one to exit (single-instance mutex).</summary>
    public const string RestartFromArgument = "--restart-from";
    private const int ErrorCancelled = 1223; // user clicked "No" on the UAC prompt
    private const int WaitForOldInstanceMs = 15000;

    public static bool IsAdministrator()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Starts an elevated copy of BetterJoy. Returns false if the user cancelled UAC or it failed.</summary>
    public static bool TryRestartAsAdministrator(out string error)
    {
        error = null;
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath)
            {
                Arguments = $"{RestartFromArgument} {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}",
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            error = Loc.Pick("Pedido de administrador cancelado.", "Administrator request cancelled.");
            return false;
        }
        catch (Win32Exception ex)
        {
            AppLog.Warn("Elevation", Loc.Pick("Não foi possível reiniciar como administrador", "Could not restart as administrator"), ex);
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Called at startup: when restarted by <see cref="TryRestartAsAdministrator"/>, wait for the old instance.</summary>
    public static void WaitForPreviousInstance(string[] args)
    {
        int idx = Array.FindIndex(args, a => string.Equals(a, RestartFromArgument, StringComparison.OrdinalIgnoreCase));
        if (idx < 0 || idx + 1 >= args.Length || !int.TryParse(args[idx + 1], out int pid)) return;
        try
        {
            using Process old = Process.GetProcessById(pid);
            old.WaitForExit(WaitForOldInstanceMs);
        }
        catch (ArgumentException)
        {
            // Already exited.
        }
    }
}
