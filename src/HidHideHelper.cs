using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace BetterJoyForCemu;

/// <summary>
/// Detects Nefarius HidHide installation and integrates app whitelisting / physical HID hiding
/// as the modern replacement for deprecated HidGuardian.
/// </summary>
public static class HidHideHelper
{
    public static string FindCliPath()
    {
        string[] candidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Nefarius Software Solutions", "HidHide", "HidHideCLI.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Nefarius Software Solutions", "HidHide", "HidHideCLI.exe")
        };

        foreach (string c in candidates)
        {
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
        }
        return null;
    }

    public static string FindGuiPath()
    {
        string cli = FindCliPath();
        if (cli == null) return null;
        string gui = Path.Combine(Path.GetDirectoryName(cli)!, "HidHideClient.exe");
        return File.Exists(gui) ? gui : null;
    }

    public static bool IsInstalled()
    {
        if (FindCliPath() != null) return true;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HidHide");
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool EnsureAppWhitelisted(out string statusMessage)
    {
        string cli = FindCliPath();
        if (cli == null)
        {
            statusMessage = "HidHide not installed.";
            return false;
        }

        string exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            statusMessage = "Unable to resolve current executable path.";
            return false;
        }

        var (code, output) = RunCli(cli, $"--app-reg \"{exePath}\"");
        statusMessage = code == 0 ? Loc.Pick("BetterJoy registado na whitelist do HidHide.", "BetterJoy registered in HidHide whitelist.") : $"HidHideCLI returned {code}: {output}";
        _whitelisted = code == 0;
        return code == 0;
    }

    // ---- Automatic hiding of the physical Nintendo HID from other apps (opt-in: "AutoHideWithHidHide") ----

    private const string HiddenIdsKey = "HidHideHiddenIds";
    private static readonly object _hideSync = new();
    private static readonly HashSet<string> _hiddenIds = new(StringComparer.OrdinalIgnoreCase);
    private static bool _whitelisted;

    public static bool AutoHideEnabled => AppSettings.GetBool("AutoHideWithHidHide", false) && FindCliPath() != null;

    /// <summary>
    /// Hides a just-opened controller from every other app (Steam, games) so they do not see double input.
    /// Only runs once BetterJoy is confirmed in the HidHide whitelist; otherwise it would hide the device from itself.
    /// Returns a log line, or null when nothing was done.
    /// </summary>
    public static string HideControllerForOtherApps(string hidPath)
    {
        if (!AutoHideEnabled) return null;
        if (!_whitelisted) return "HidHide: BetterJoy não está na whitelist (executar como administrador?) — ocultação automática ignorada.";

        string id = HidPathToInstanceId(hidPath);
        if (string.IsNullOrEmpty(id)) return null;

        lock (_hideSync)
        {
            if (_hiddenIds.Contains(id)) return null;
            string cli = FindCliPath();
            var (code, output) = RunCli(cli, $"--dev-hide \"{id}\"");
            if (code != 0) return Loc.Pick($"HidHide: não foi possível ocultar o comando ({code}: {output}).", $"HidHide: could not hide the controller ({code}: {output}).");
            RunCli(cli, "--cloak-on");
            _hiddenIds.Add(id);
            PersistHiddenIdsUnsafe();
        }
        return "HidHide: comando ocultado para outras apps (visível só para o BetterJoy).";
    }

    /// <summary>Unhides every device BetterJoy hid (on exit). Leaves devices hidden by the user untouched.</summary>
    public static void UnhideAll()
    {
        lock (_hideSync)
        {
            string cli = FindCliPath();
            if (cli != null)
            {
                foreach (string id in _hiddenIds) RunCli(cli, $"--dev-unhide \"{id}\"");
            }
            _hiddenIds.Clear();
            PersistHiddenIdsUnsafe();
        }
    }

    /// <summary>After a crash, devices hidden in the previous session stay hidden: unhide them at startup.</summary>
    public static int RestoreStaleHiddenDevices()
    {
        string stored = AppSettings.GetString(HiddenIdsKey, "");
        if (string.IsNullOrWhiteSpace(stored)) return 0;
        lock (_hideSync)
        {
            foreach (string id in stored.Split('|', StringSplitOptions.RemoveEmptyEntries)) _hiddenIds.Add(id);
        }
        int count = _hiddenIds.Count;
        UnhideAll();
        return count;
    }

    private static void PersistHiddenIdsUnsafe() =>
        AppSettings.SetAndSave(HiddenIdsKey, string.Join("|", _hiddenIds));

    public static bool TryHideDevicePath(string hidPath, bool hide)
    {
        string cli = FindCliPath();
        if (cli == null || string.IsNullOrWhiteSpace(hidPath)) return false;

        string instanceId = HidPathToInstanceId(hidPath);
        if (string.IsNullOrEmpty(instanceId)) return false;

        string arg = hide ? $"--dev-hide \"{instanceId}\"" : $"--dev-unhide \"{instanceId}\"";
        var (code, _) = RunCli(cli, arg);
        return code == 0;
    }

    public static string HidPathToInstanceId(string hidPath)
    {
        // Convert \\?\hid#vid_057e&pid_2009#8&...#{guid} -> HID\VID_057E&PID_2009\8&...
        if (string.IsNullOrWhiteSpace(hidPath)) return string.Empty;
        string trimmed = hidPath;
        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring(4);
        }
        int lastHash = trimmed.LastIndexOf("#{", StringComparison.Ordinal);
        if (lastHash > 0)
        {
            trimmed = trimmed.Substring(0, lastHash);
        }
        return trimmed.Replace('#', '\\').ToUpperInvariant();
    }

    public static void LaunchGuiOrDownloadPage()
    {
        string gui = FindGuiPath();
        try
        {
            if (gui != null)
            {
                Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo("https://github.com/nefarius/HidHide/releases") { UseShellExecute = true });
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppLog.Warn("HidHide", Loc.Pick("Não foi possível abrir o HidHide nem a página de download", "Could not open HidHide or its download page"), ex);
        }
    }

    private static (int ExitCode, string Output) RunCli(string cliPath, string args)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = cliPath,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(3000))
            {
                try { proc.Kill(); } catch (InvalidOperationException) { }
                return (-1, "HidHideCLI timed out.");
            }
            return (proc.ExitCode, (stdout + " " + stderr).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
