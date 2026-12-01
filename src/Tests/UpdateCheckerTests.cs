using System;
using BetterJoyForCemu;

namespace BetterJoy.Tests;

public static class UpdateCheckerTests
{
    private static readonly Version Current = new(8, 0, 0);

    private static string Release(string tag, bool prerelease = false, bool draft = false,
        string url = "https://github.com/SirMustaxe/BetterJoy/releases/tag/x") =>
        $"{{\"tag_name\":\"{tag}\",\"name\":\"BetterJoy {tag}\",\"html_url\":\"{url}\"," +
        $"\"prerelease\":{prerelease.ToString().ToLowerInvariant()},\"draft\":{draft.ToString().ToLowerInvariant()}}}";

    [Test]
    public static void ParsesCommonTagFormats()
    {
        Assert.True(UpdateChecker.TryParseVersion("v8.1", out Version a));
        Assert.Equal(new Version(8, 1, 0), a, "v8.1");
        Assert.True(UpdateChecker.TryParseVersion("8.1.2", out Version b));
        Assert.Equal(new Version(8, 1, 2), b, "8.1.2");
        Assert.True(UpdateChecker.TryParseVersion("V9.0.0-beta", out Version c));
        Assert.Equal(new Version(9, 0, 0), c, "suffix ignored");
        Assert.True(UpdateChecker.TryParseVersion("v10", out Version d));
        Assert.Equal(new Version(10, 0, 0), d, "major only");
        Assert.False(UpdateChecker.TryParseVersion("latest", out _), "no version");
        Assert.False(UpdateChecker.TryParseVersion("", out _), "empty");
    }

    [Test]
    public static void NewerReleaseIsReported()
    {
        UpdateInfo u = UpdateChecker.ParseLatestRelease(Release("v8.1.0"), Current);
        Assert.NotNull(u, "8.1.0 > 8.0.0");
        Assert.Equal(new Version(8, 1, 0), u.Version);
        Assert.True(u.PageUrl.StartsWith("https://github.com/", StringComparison.Ordinal), "page url");
    }

    [Test]
    public static void SameOlderPrereleaseOrDraftAreIgnored()
    {
        Assert.Null(UpdateChecker.ParseLatestRelease(Release("v8.0.0"), Current), "same version");
        Assert.Null(UpdateChecker.ParseLatestRelease(Release("v7.1"), Current), "older");
        Assert.Null(UpdateChecker.ParseLatestRelease(Release("v9.0", prerelease: true), Current), "prerelease");
        Assert.Null(UpdateChecker.ParseLatestRelease(Release("v9.0", draft: true), Current), "draft");
    }

    [Test]
    public static void OnlyGitHubPagesAreOpened()
    {
        Assert.Null(UpdateChecker.ParseLatestRelease(Release("v9.0", url: "https://evil.example/download"), Current),
            "a non-GitHub link is never offered");
    }

    [Test]
    public static void RepositorySettingIsValidated()
    {
        Assert.True(UpdateChecker.IsValidRepository("SirMustaxe/BetterJoy"));
        Assert.False(UpdateChecker.IsValidRepository("owner/../../x"), "path traversal");
        Assert.False(UpdateChecker.IsValidRepository("https://x/y"), "full url");
        Assert.False(UpdateChecker.IsValidRepository(""), "empty");
    }
}
