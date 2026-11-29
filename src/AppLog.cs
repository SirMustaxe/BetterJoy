using System;
using System.IO;

namespace BetterJoyForCemu;

/// <summary>
/// Central log for recoverable problems that used to be swallowed by empty catch blocks.
/// Writes to BetterJoy_error.log (rotated at <see cref="MaxBytes"/>) and, when <c>toUi</c> is set,
/// to the main window's log box so the user sees why something (e.g. a profile) is missing.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Sync = new();
    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "BetterJoy_error.log");

    /// <summary>Raised for UI-visible messages; MainForm subscribes and appends them to its log box.</summary>
    public static event Action<string> UiMessage;

    public static void Warn(string source, string message, Exception ex = null, bool toUi = true)
    {
        string detail = ex == null ? message : $"{message} ({ex.GetType().Name}: {ex.Message})";
        Write("WARN", source, detail, ex);
        if (toUi) UiMessage?.Invoke(Loc.Pick($"Aviso: {detail}\r\n", $"Warning: {detail}\r\n"));
    }

    public static void Error(string source, Exception ex)
    {
        Write("ERROR", source, ex?.Message ?? "unknown error", ex);
    }

    private static void Write(string level, string source, string message, Exception ex)
    {
        try
        {
            lock (Sync)
            {
                RotateIfNeeded();
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {level} {source}: {message}";
                if (ex != null && level == "ERROR") line += Environment.NewLine + ex;
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        }
        catch (Exception logEx) when (logEx is IOException or UnauthorizedAccessException)
        {
            // Logging must never crash the app (e.g. read-only folder); the UI message still goes out.
        }
    }

    private static void RotateIfNeeded()
    {
        var info = new FileInfo(LogPath);
        if (!info.Exists || info.Length < MaxBytes) return;
        string old = LogPath + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(LogPath, old);
    }
}
