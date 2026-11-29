using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BetterJoyForCemu;

/// <summary>
/// Switches the global profile while a game/app listed in a profile's <see cref="ControllerProfile.AutoApps"/>
/// has the foreground window, and restores the previous profile when it loses focus.
/// Runs on the UI thread (WinForms timer), so it can update the main window directly.
/// </summary>
public sealed class AutoProfileService : IDisposable
{
    private const int PollIntervalMs = 1000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private readonly MainForm _form;
    private readonly Timer _timer;
    private readonly int _ownPid = Environment.ProcessId;

    private string _autoAppliedId;        // profile we switched to automatically (null = none active)
    private ControllerProfile _restoreTo; // profile to restore when the app loses focus

    public AutoProfileService(MainForm form)
    {
        _form = form ?? throw new ArgumentNullException(nameof(form));
        _timer = new Timer { Interval = PollIntervalMs };
        _timer.Tick += (_, _) => Poll();
    }

    public bool Enabled
    {
        get => _timer.Enabled;
        set
        {
            _timer.Enabled = value;
            if (!value) RestoreIfAutoApplied();
        }
    }

    private void Poll()
    {
        try
        {
            string exe = GetForegroundProcessName(out uint pid);
            if (exe == null || pid == _ownPid) return; // keep state while BetterJoy itself is focused

            // The user picked another profile by hand while we were in control: stop managing it.
            if (_autoAppliedId != null && ProfileManager.ActiveProfile?.Id != _autoAppliedId)
            {
                _autoAppliedId = null;
                _restoreTo = null;
            }

            ControllerProfile match = FindProfileForApp(exe);
            if (match != null)
            {
                if (match.Id == ProfileManager.ActiveProfile?.Id) return;
                if (_autoAppliedId == null) _restoreTo = ProfileManager.ActiveProfile;
                _autoAppliedId = match.Id;
                _form.ActivateProfileFromController(match, persist: false);
                _form.AppendTextBox(Loc.Pick($"Auto-perfil: {exe} -> {match.Name}\r\n", $"Auto-profile: {exe} -> {match.Name}\r\n"));
                Notifications.ProfileChanged(null, $"{match.Name} ({exe})");
            }
            else
            {
                RestoreIfAutoApplied();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            // The foreground process exited between calls; try again on the next tick.
        }
    }

    private void RestoreIfAutoApplied()
    {
        if (_autoAppliedId == null) return;
        ControllerProfile restore = _restoreTo;
        _autoAppliedId = null;
        _restoreTo = null;
        if (restore == null) return;
        _form.ActivateProfileFromController(restore, persist: false);
        _form.AppendTextBox(Loc.Pick($"Auto-perfil: reposto {restore.Name}\r\n", $"Auto-profile: restored {restore.Name}\r\n"));
    }

    private static ControllerProfile FindProfileForApp(string exe)
    {
        foreach (ControllerProfile profile in ProfileManager.GetAllProfiles())
        {
            if (profile.AutoApps == null) continue;
            foreach (string app in profile.AutoApps)
            {
                if (MatchesApp(app, exe)) return profile;
            }
        }
        return null;
    }

    /// <summary>"Cemu.exe", "cemu" and "C:\Games\Cemu.exe" all match the process "Cemu.exe".</summary>
    public static bool MatchesApp(string configured, string exe)
    {
        if (string.IsNullOrWhiteSpace(configured) || string.IsNullOrWhiteSpace(exe)) return false;
        string name = Path.GetFileName(configured.Trim());
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        return string.Equals(name, exe, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetForegroundProcessName(out uint pid)
    {
        pid = 0;
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out pid);
        if (pid == 0) return null;
        using Process proc = Process.GetProcessById((int)pid);
        return proc.ProcessName + ".exe";
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
    }
}
