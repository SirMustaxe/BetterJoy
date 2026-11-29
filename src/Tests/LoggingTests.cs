using System;
using System.Collections.Generic;
using System.IO;
using BetterJoyForCemu;

namespace BetterJoy.Tests;

/// <summary>Problems that used to be swallowed silently must now be reported.</summary>
public static class LoggingTests
{
    [Test]
    public static void CorruptProfile_IsReportedAndOthersStillLoad()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "profiles");
        Directory.CreateDirectory(dir);
        string bad = Path.Combine(dir, "zz_broken_test.json");
        File.WriteAllText(bad, "{ \"Name\": \"Broken\", ");

        var messages = new List<string>();
        void Capture(string m) => messages.Add(m);
        AppLog.UiMessage += Capture;
        try
        {
            ProfileManager.Init();
        }
        finally
        {
            AppLog.UiMessage -= Capture;
            File.Delete(bad);
        }

        Assert.True(messages.Exists(m => m.Contains("zz_broken_test.json", StringComparison.Ordinal)),
            "warning names the broken file");
        Assert.NotNull(ProfileManager.FindById("xbox_360"), "built-in profiles still load");
    }

    [Test]
    public static void ProfileWithoutName_IsReported()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "profiles");
        Directory.CreateDirectory(dir);
        string noName = Path.Combine(dir, "zz_noname_test.json");
        // A missing "Name" falls back to the class default; an explicitly empty name is the case to reject.
        File.WriteAllText(noName, "{ \"Id\": \"x\", \"Name\": \"\" }");

        var messages = new List<string>();
        void Capture(string m) => messages.Add(m);
        AppLog.UiMessage += Capture;
        try
        {
            ProfileManager.Init();
        }
        finally
        {
            AppLog.UiMessage -= Capture;
            File.Delete(noName);
        }

        Assert.True(messages.Exists(m => m.Contains("zz_noname_test.json", StringComparison.Ordinal)), "warning names the file");
    }
}
