using System;
using System.Drawing;
using System.IO;
using System.Reflection;

namespace BetterJoyForCemu.Properties;

internal static class Resources
{
    private static readonly Assembly _asm = typeof(Resources).Assembly;

    private static Bitmap LoadBitmap(string name)
    {
        using Stream stream = _asm.GetManifestResourceStream($"BetterJoyForCemu.Resources.{name}.png");
        if (stream == null) return new Bitmap(1, 1);
        using var tmp = new Bitmap(stream);
        return new Bitmap(tmp);
    }

    private static Icon LoadIcon(string name)
    {
        using Stream stream = _asm.GetManifestResourceStream($"BetterJoyForCemu.Resources.{name}.ico");
        return stream != null ? new Icon(stream) : SystemIcons.Application;
    }

    internal static Icon betterjoyforcemu_icon { get; } = LoadIcon("app");
    internal static Bitmap cross { get; } = LoadBitmap("cross");
    internal static Bitmap jc_left { get; } = LoadBitmap("jc_left");
    internal static Bitmap jc_left_s { get; } = LoadBitmap("jc_left_s");
    internal static Bitmap jc_right { get; } = LoadBitmap("jc_right");
    internal static Bitmap jc_right_s { get; } = LoadBitmap("jc_right_s");
    internal static Bitmap pro { get; } = LoadBitmap("pro");
    internal static Bitmap snes { get; } = LoadBitmap("snes");
}
