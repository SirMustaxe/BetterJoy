using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace BetterJoyForCemu;

/// <summary>
/// Exports/imports every BetterJoy setting as one .bjbackup file (a zip): the app config (incl. per-controller
/// profile assignments), the 'settings' file, calibration.json, 3rdPartyControllers and all profiles.
/// The on-disk files stay as they are (no format migration); this is for backups and moving to another PC.
/// Import only accepts the known file names (no path traversal) and first saves the current settings.
/// </summary>
public static class SettingsBackup
{
    public const string Extension = ".bjbackup";
    private const string ProfilesFolder = "profiles";

    private static readonly string[] RootFiles =
    {
        "BetterJoyForCemu.exe.config", "settings", "calibration.json", "3rdPartyControllers"
    };

    /// <summary>Writes all settings to <paramref name="zipPath"/>. Returns the number of files saved.</summary>
    public static int Export(string zipPath, string baseDir = null)
    {
        baseDir ??= AppContext.BaseDirectory;
        string tmp = zipPath + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);

        int count = 0;
        using (ZipArchive zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (string name in RootFiles)
            {
                string path = Path.Combine(baseDir, name);
                if (!File.Exists(path)) continue;
                zip.CreateEntryFromFile(path, name);
                count++;
            }
            string profiles = Path.Combine(baseDir, ProfilesFolder);
            if (Directory.Exists(profiles))
            {
                foreach (string file in Directory.GetFiles(profiles, "*.json"))
                {
                    zip.CreateEntryFromFile(file, ProfilesFolder + "/" + Path.GetFileName(file));
                    count++;
                }
            }
        }
        if (File.Exists(zipPath)) File.Delete(zipPath);
        File.Move(tmp, zipPath);
        return count;
    }

    /// <summary>
    /// True for the entries an import may write: the known root files and profiles/*.json (flat names only).
    /// </summary>
    public static bool IsAllowedEntry(string entryName)
    {
        if (string.IsNullOrEmpty(entryName)) return false;
        string name = entryName.Replace('\\', '/');
        if (RootFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;

        string prefix = ProfilesFolder + "/";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        string file = name.Substring(prefix.Length);
        return file.Length > ".json".Length
            && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && !file.Contains("..", StringComparison.Ordinal);
    }

    /// <summary>
    /// Saves the current settings next to the app (settings_before_import_*.bjbackup), then restores the backup.
    /// Returns the safety-copy path and the number of files restored. BetterJoy must be restarted afterwards.
    /// </summary>
    public static (string SafetyCopy, int Restored) Import(string zipPath, string baseDir = null)
    {
        baseDir ??= AppContext.BaseDirectory;
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        List<ZipArchiveEntry> entries = zip.Entries.Where(e => IsAllowedEntry(e.FullName)).ToList();
        if (entries.Count == 0)
        {
            throw new InvalidDataException(Loc.Pick("O ficheiro não contém definições do BetterJoy.", "The file contains no BetterJoy settings."));
        }

        string safety = Path.Combine(baseDir, $"settings_before_import_{DateTime.Now:yyyyMMdd_HHmmss}{Extension}");
        Export(safety, baseDir);

        Directory.CreateDirectory(Path.Combine(baseDir, ProfilesFolder));
        foreach (ZipArchiveEntry entry in entries)
        {
            string target = Path.GetFullPath(Path.Combine(baseDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase)) continue;
            entry.ExtractToFile(target, overwrite: true);
        }
        return (safety, entries.Count);
    }
}
