using System;
using System.Security;
using Microsoft.Win32;

namespace BetterJoyForCemu;

/// <summary>
/// "Start with Windows": a per-user Run entry (HKCU, no admin needed) that launches BetterJoy minimized to the tray.
/// </summary>
public static class StartupManager
{
    public const string TrayArgument = "--tray";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BetterJoy";

    private static string Command => $"\"{Environment.ProcessPath}\" {TrayArgument}";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Adds or removes the Run entry. Returns an error message, or null on success.</summary>
    public static string SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (enabled) key.SetValue(ValueName, Command, RegistryValueKind.String);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return ex.Message;
        }
    }

    /// <summary>Keeps the Run entry pointing at this exe if the BetterJoy folder was moved.</summary>
    public static void RefreshPathIfEnabled()
    {
        if (!IsEnabled()) return;
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(ValueName) as string != Command) key?.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Not fatal: the stale entry simply keeps its old path.
        }
    }
}
