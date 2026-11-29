using System;
using System.IO;
using System.IO.Compression;
using BetterJoyForCemu;

namespace BetterJoy.Tests;

public static class SettingsBackupTests
{
    private static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bj_backup_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Test]
    public static void ExportThenImport_RestoresAllFiles()
    {
        string src = NewTempDir(), dst = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(src, "settings"), "ProgressiveScan 1");
            File.WriteAllText(Path.Combine(src, "calibration.json"), "{}");
            Directory.CreateDirectory(Path.Combine(src, "profiles"));
            File.WriteAllText(Path.Combine(src, "profiles", "mine.json"), "{\"Name\":\"Mine\"}");
            string zip = Path.Combine(src, "out.bjbackup");

            Assert.Equal(3, SettingsBackup.Export(zip, src), "exported files");

            File.WriteAllText(Path.Combine(dst, "settings"), "old");
            var (safety, restored) = SettingsBackup.Import(zip, dst);

            Assert.Equal(3, restored, "restored files");
            Assert.Equal("ProgressiveScan 1", File.ReadAllText(Path.Combine(dst, "settings")));
            Assert.True(File.Exists(Path.Combine(dst, "profiles", "mine.json")), "profile restored");
            Assert.True(File.Exists(safety), "previous settings saved before import");
        }
        finally
        {
            Directory.Delete(src, true);
            Directory.Delete(dst, true);
        }
    }

    [Test]
    public static void Import_IgnoresUnknownAndTraversalEntries()
    {
        string dir = NewTempDir();
        try
        {
            string zip = Path.Combine(dir, "evil.bjbackup");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                Write(z, "../escape.txt", "x");
                Write(z, "profiles/../../escape.json", "x");
                Write(z, "BetterJoyForCemu.exe", "x");
                Write(z, "settings", "ok");
            }
            string target = Path.Combine(dir, "app");
            Directory.CreateDirectory(target);

            var (_, restored) = SettingsBackup.Import(zip, target);

            Assert.Equal(1, restored, "only 'settings' accepted");
            Assert.False(File.Exists(Path.Combine(dir, "escape.txt")), "no path traversal");
            Assert.False(File.Exists(Path.Combine(target, "BetterJoyForCemu.exe")), "no executables");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void Import_RejectsFileWithoutSettings()
    {
        string dir = NewTempDir();
        try
        {
            string zip = Path.Combine(dir, "empty.bjbackup");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create)) Write(z, "readme.txt", "x");
            bool threw = false;
            try { SettingsBackup.Import(zip, dir); }
            catch (InvalidDataException) { threw = true; }
            Assert.True(threw, "InvalidDataException for a zip with no BetterJoy settings");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public static void AllowedEntries()
    {
        Assert.True(SettingsBackup.IsAllowedEntry("profiles/xbox_360.json"));
        Assert.True(SettingsBackup.IsAllowedEntry("calibration.json"));
        Assert.False(SettingsBackup.IsAllowedEntry("profiles/sub/x.json"), "nested folder");
        Assert.False(SettingsBackup.IsAllowedEntry("profiles/x.exe"), "not json");
        Assert.False(SettingsBackup.IsAllowedEntry("profiles/.json"), "empty name");
        Assert.False(SettingsBackup.IsAllowedEntry(""), "empty");
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open());
        w.Write(content);
    }
}
